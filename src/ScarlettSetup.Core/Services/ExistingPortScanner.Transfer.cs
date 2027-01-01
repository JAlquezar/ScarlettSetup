using ScarlettSetup.Core.Models;
using ScarlettSetup.Core.Services.Ports;

namespace ScarlettSetup.Core.Services;

public static partial class ExistingPortScanner
{
    /// <summary>What belongs to the player and is brought, or not, on its own.</summary>
    private static readonly string[] PlayerFolders = ["cache", "data", "data-online", "mods", "saves"];

    /// <summary>
    /// What is worth bringing from a folder, and to which port. The program of an old port is brought too: it cannot
    /// be downloaded any more. When the folder only has the player's things, they go to a port that can be installed.
    /// </summary>
    public static PortImportPlan PlanImport(
        PortInspection source, IReadOnlyList<PortCatalogEntry> catalog, PortCatalogEntry recommended, bool move)
    {
        PortCatalogEntry? own = catalog.FirstOrDefault(p => p.Id.Equals(source.SuggestedTargetPortId, StringComparison.OrdinalIgnoreCase));
        bool program = own is not null && source.HasBinaries;
        PortCatalogEntry? heir = own?.Id == "vodka-nvidia" ? catalog.FirstOrDefault(p => p.Id == "vodka-continued" && p.CanInstall) : null;
        PortCatalogEntry target = program || own is { CanInstall: true } ? own! : heir ?? recommended;
        return new PortImportPlan(
            source,
            target,
            IncludeBinaries: program,
            IncludeRuntimes: program && source.HasRuntimes,
            // Prepared shaders belong to an engine. VODKA Continued asks to keep the ones of VODKA; for the others nobody says so.
            IncludeCache: source.CacheFileCount > 0 && (target == own || target == heir),
            IncludeSaves: source.HasSaves,
            IncludeMods: source.ModCount > 0,
            MoveInsteadOfCopy: move);
    }

    private static PortImportResult ImportCore(
        PortImportPlan plan,
        string targetRoot,
        string? gameDir,
        IProgress<double>? progress,
        IProgress<string>? log,
        CancellationToken ct)
    {
        PortInspection src = plan.Source;
        string fullTarget = Path.GetFullPath(targetRoot);
        if (fullTarget.Equals(Path.GetFullPath(src.SourceFolder), StringComparison.OrdinalIgnoreCase)
            || (!string.IsNullOrEmpty(src.CompanionBinDir) && fullTarget.Equals(Path.GetFullPath(src.CompanionBinDir), StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException("Source and target port folders are identical.");
        }

        Directory.CreateDirectory(fullTarget);
        string targetRuntimeDir = plan.TargetPort.ExeRelativePath.StartsWith("bin", StringComparison.OrdinalIgnoreCase)
            ? Path.Combine(fullTarget, "bin")
            : fullTarget;
        string programDir = src.CompanionBinDir ?? src.SourceFolder;
        bool whole = !plan.TargetPort.Retired && HoldsProgramOf(plan.TargetPort, programDir);

        var ops = new List<(string Src, string Dst, bool MoveFile)>();
        var createdDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (plan.IncludeBinaries && whole)
        {
            QueueWholePort(programDir, fullTarget, plan.MoveInsteadOfCopy, ops);
        }
        else
        {
            if (plan.IncludeBinaries)
                QueueBinaries(programDir, fullTarget, targetRuntimeDir, plan.MoveInsteadOfCopy, ops);
            if (plan.IncludeRuntimes)
                QueueRuntimes(programDir, targetRuntimeDir, plan.MoveInsteadOfCopy, ops);
        }
        if (plan.IncludeCache && !string.IsNullOrEmpty(src.CacheDir))
            QueueTree(src.CacheDir, Path.Combine(fullTarget, "cache"), plan.MoveInsteadOfCopy, ops);
        if (plan.IncludeSaves && !string.IsNullOrEmpty(src.DataDir))
            QueueTree(src.DataDir, Path.Combine(fullTarget, "data"), plan.MoveInsteadOfCopy, ops);
        if (plan.IncludeMods && !string.IsNullOrEmpty(src.ModsDir))
            QueueTree(src.ModsDir, Path.Combine(fullTarget, "mods"), plan.MoveInsteadOfCopy, ops);

        if (plan.IncludeSaves) KeepPresentSaves(fullTarget, log);

        int total = ops.Count;
        int done = 0;
        long bytes = 0;
        int lastTick = Environment.TickCount;

        foreach ((string srcFile, string dstFile, bool move) in ops)
        {
            ct.ThrowIfCancellationRequested();
            string? dstDir = Path.GetDirectoryName(dstFile);
            if (!string.IsNullOrEmpty(dstDir) && createdDirs.Add(dstDir))
                Directory.CreateDirectory(dstDir);

            try
            {
                long len = new FileInfo(srcFile).Length;
                if (move)
                    File.Move(srcFile, dstFile, overwrite: true);
                else
                    File.Copy(srcFile, dstFile, overwrite: true);
                bytes += len;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (move)
                {
                    File.Copy(srcFile, dstFile, overwrite: true);
                    try { File.Delete(srcFile); } catch { }
                }
                else
                {
                    log?.Report($"[import] not copied: {srcFile}: {ex.Message}");
                }
            }

            done++;
            int now = Environment.TickCount;
            if (total > 0 && (done == total || (done % 100 == 0 && (now - lastTick) >= 180)))
            {
                lastTick = now;
                progress?.Report(Math.Clamp((double)done / total, 0.0, 1.0));
            }
        }

        // Without the program there is nothing installed yet: the mark is for who installs it.
        if (plan.IncludeBinaries)
        {
            string tag = string.IsNullOrWhiteSpace(src.DetectedVersionTag) ? "imported" : src.DetectedVersionTag;
            PortInstaller.WriteMarks(plan.TargetPort, fullTarget, tag, $"imported:{Path.GetFileName(src.SourceFolder)}", gameDir);
        }

        progress?.Report(1.0);
        log?.Report($"[import] {done:N0} files ({bytes / 1048576.0:F1} MB) -> {fullTarget}");
        return new PortImportResult(done, bytes, fullTarget);
    }

    /// <summary>The port that receives may have been played already: its saves are put aside, not written over.</summary>
    private static void KeepPresentSaves(string target, IProgress<string>? log)
    {
        string present = Path.Combine(target, "data");
        if (!Directory.Exists(present)) return;
        string aside = Path.Combine(target, $"data-before-import-{DateTime.Now:yyyyMMdd-HHmmss}");
        foreach (string file in Directory.EnumerateFiles(present, "*", SearchOption.AllDirectories))
        {
            string copy = Path.Combine(aside, Path.GetRelativePath(present, file));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(file, copy);
        }
        if (Directory.Exists(aside)) log?.Report($"[import] previous saves kept in {aside}");
    }

    private static bool HoldsProgramOf(PortCatalogEntry port, string folder) =>
        new[] { port.ExeRelativePath, port.LauncherRelativePath }.Any(p => p.Length > 0 && File.Exists(Path.Combine(folder, p)));

    /// <summary>The newer ports have folders of their own, and all of them are needed.</summary>
    private static void QueueWholePort(string source, string target, bool move, List<(string, string, bool)> ops)
    {
        foreach (string file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(source, file);
            string top = relative.Split(Path.DirectorySeparatorChar)[0];
            if (IgnoredRootFiles.Contains(relative, StringComparer.OrdinalIgnoreCase)
                || PlayerFolders.Concat(IgnoredSubdirs).Contains(top, StringComparer.OrdinalIgnoreCase))
                continue;
            ops.Add((file, Path.Combine(target, relative), move));
        }
    }

    private static void QueueBinaries(string binRoot, string targetRoot, string targetRuntimeDir, bool move, List<(string, string, bool)> ops)
    {
        if (!Directory.Exists(binRoot)) return;
        foreach (string file in Directory.EnumerateFiles(binRoot, "*", SearchOption.TopDirectoryOnly))
        {
            string name = Path.GetFileName(file);
            if (IgnoredRootFiles.Contains(name, StringComparer.OrdinalIgnoreCase)) continue;
            string destBase = name.Equals("SDL3.dll", StringComparison.OrdinalIgnoreCase) ? targetRuntimeDir : targetRoot;
            ops.Add((file, Path.Combine(destBase, name), move));
        }
        foreach (string sub in TopBinaryExtras)
        {
            string subPath = Path.Combine(binRoot, sub);
            if (Directory.Exists(subPath))
                QueueTree(subPath, Path.Combine(targetRoot, sub), move, ops, skipSubdirs: sub == "bin" ? RuntimeFolders : null);
        }
    }

    private static void QueueRuntimes(string binRoot, string targetRuntimeDir, bool move, List<(string, string, bool)> ops)
    {
        if (!Directory.Exists(binRoot)) return;
        string sdl = Path.Combine(binRoot, "SDL3.dll");
        if (File.Exists(sdl))
            ops.Add((sdl, Path.Combine(targetRuntimeDir, "SDL3.dll"), move));

        string searchBase = Directory.Exists(Path.Combine(binRoot, "bin")) ? Path.Combine(binRoot, "bin") : binRoot;
        foreach (string folder in RuntimeFolders)
        {
            string dir = Path.Combine(searchBase, folder);
            if (Directory.Exists(dir))
                QueueTree(dir, Path.Combine(targetRuntimeDir, folder), move, ops);
        }
    }

    private static void QueueTree(string srcDir, string dstDir, bool move, List<(string, string, bool)> ops, string[]? skipSubdirs = null)
    {
        if (!Directory.Exists(srcDir)) return;
        foreach (string file in Directory.EnumerateFiles(srcDir, "*", SearchOption.AllDirectories))
        {
            string rel = Path.GetRelativePath(srcDir, file);
            if (IgnoredSubdirs.Any(s => rel.StartsWith(s + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)))
                continue;
            if (skipSubdirs is not null && skipSubdirs.Any(s => rel.StartsWith(s + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)))
                continue;
            ops.Add((file, Path.Combine(dstDir, rel), move));
        }
    }
}
