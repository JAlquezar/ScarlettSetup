using System.Text.Json;
using System.Text.RegularExpressions;
using ScarlettSetup.Core.Models;

namespace ScarlettSetup.Core.Services;

public static class ExistingPortScanner
{
    private static readonly string[] RuntimeFolders =
        ["D3D12", "dlss", "dlss-int8", "fsr", "streamline", "mfg", "xess", "ultrawide"];

    private static readonly string[] TopBinaryExtras =
        ["shader-replace", "scripts", "licenses", "bin"];

    private static readonly string[] IgnoredRootFiles =
        ["Uninstall.exe", "launcher-config.json", "vodka-launcher.exe", "installed-runner.json"];

    private static readonly string[] IgnoredSubdirs =
        ["webview", "EBWebView", "logs"];

    public static IReadOnlyList<DetectedPortSource> DiscoverKnownSources(
        IPlatformProbe probe,
        string? gameDir = null)
    {
        var list = new List<DetectedPortSource>();
        string? roaming = probe.UserRoamingAppDataDir;
        string? local = probe.UserLocalAppDataDir;

        if (!string.IsNullOrWhiteSpace(roaming))
        {
            TryAddCandidate(list, "VODKA Launcher (Roaming)", Path.Combine(roaming, "app.skuza.vodka"), "vodka-nvidia", "Caché de shaders/pipelines y partidas");
        }

        if (!string.IsNullOrWhiteSpace(local))
        {
            TryAddCandidate(list, "VODKA binarios (Local)", Path.Combine(local, "VODKA"), "vodka-nvidia", "Ejecutable y runtimes DLSS/Streamline");
            TryAddCandidate(list, "CNF-Larp (Local)", Path.Combine(local, "CNF-Larp"), "larpcity-nvidia", "Instalación externa Larp");
            TryAddCandidate(list, "CNF-Larp-AMD (Local)", Path.Combine(local, "CNF-Larp-AMD"), "larpcity-amd", "Instalación externa Larp AMD");
            TryAddCandidate(list, "CNF-Larp-Community", Path.Combine(local, "CNF-Larp-Community"), "larpcity-nvidia", "Instalación comunitaria Larp");
            TryAddCandidate(list, "Victory (Local)", Path.Combine(local, "victory"), "larpcity-nvidia", "Instalación externa Victory");
            TryAddCandidate(list, "AmericasLauncher", Path.Combine(local, "AmericasLauncher"), "larpcity-nvidia", "Datos de AmericasLauncher");
        }

        if (!string.IsNullOrWhiteSpace(gameDir))
        {
            TryAddCandidate(list, "LarpCity legado (_port\\larpcity\\Larp)", Path.Combine(gameDir, "_port", "larpcity", "Larp"), "larpcity-nvidia", "Runner, caché de pipelines y partidas");
        }

        return list;
    }

    public static Task<PortInspection> InspectFolderAsync(
        string folder,
        IReadOnlyList<PortCatalogEntry> catalog,
        CancellationToken ct = default) =>
        Task.Run(() => InspectCore(folder, catalog, ct), ct);

    public static Task<PortImportResult> ImportAsync(
        PortImportPlan plan,
        string targetRoot,
        string? gameDir,
        IProgress<double>? progress = null,
        IProgress<string>? log = null,
        CancellationToken ct = default) =>
        Task.Run(() => ImportCore(plan, targetRoot, gameDir, progress, log, ct), ct);

    private static PortInspection InspectCore(
        string folder,
        IReadOnlyList<PortCatalogEntry> catalog,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
            throw new DirectoryNotFoundException($"Folder not found: {folder}");

        string fullSource = Path.GetFullPath(folder);
        string? companionBin = null;
        string? cacheDir = Directory.Exists(Path.Combine(fullSource, "cache")) ? Path.Combine(fullSource, "cache") : null;
        string? dataDir = Directory.Exists(Path.Combine(fullSource, "data")) ? Path.Combine(fullSource, "data") : null;
        string? modsDir = Directory.Exists(Path.Combine(fullSource, "mods")) ? Path.Combine(fullSource, "mods") : null;
        string? shaderReplaceDir = FindExistingSubdir(fullSource, "shader-replace", Path.Combine("bin", "shader-replace"));
        bool isSplitVodka = false;

        string vodkaCfg = Path.Combine(fullSource, "launcher-config.json");
        if (File.Exists(vodkaCfg))
        {
            isSplitVodka = true;
            TryApplyVodkaConfig(vodkaCfg, ref companionBin, ref cacheDir, ref dataDir, ref shaderReplaceDir);
        }

        string roamingVodka = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "app.skuza.vodka");
        string localVodka = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VODKA");

        if (isSplitVodka && (companionBin is null || !Directory.Exists(companionBin)) && File.Exists(Path.Combine(localVodka, "vodka.exe")))
            companionBin = localVodka;

        if (File.Exists(Path.Combine(fullSource, "vodka.exe")) && cacheDir is null && Directory.Exists(Path.Combine(roamingVodka, "cache")))
        {
            isSplitVodka = true;
            companionBin = fullSource;
            cacheDir = Path.Combine(roamingVodka, "cache");
            if (Directory.Exists(Path.Combine(roamingVodka, "data")))
                dataDir = Path.Combine(roamingVodka, "data");
        }

        string binProbeRoot = companionBin ?? fullSource;
        shaderReplaceDir ??= FindExistingSubdir(binProbeRoot, "shader-replace", Path.Combine("bin", "shader-replace"));
        if (modsDir is null && Directory.Exists(Path.Combine(binProbeRoot, "mods")))
            modsDir = Path.Combine(binProbeRoot, "mods");

        bool hasVodkaExe = File.Exists(Path.Combine(binProbeRoot, "vodka.exe"));
        bool hasLarpExe = File.Exists(Path.Combine(binProbeRoot, "bin", "larp.exe"));
        bool hasRootExe = Directory.EnumerateFiles(binProbeRoot, "*.exe", SearchOption.TopDirectoryOnly)
            .Any(p => !Path.GetFileName(p).Equals("Uninstall.exe", StringComparison.OrdinalIgnoreCase)
                   && !Path.GetFileName(p).Equals("vodka-launcher.exe", StringComparison.OrdinalIgnoreCase));
        bool hasBinaries = hasVodkaExe || hasLarpExe || hasRootExe || Directory.Exists(Path.Combine(binProbeRoot, "bin"));

        bool hasRuntimes = RuntimeFolders.Any(f =>
            Directory.Exists(Path.Combine(binProbeRoot, f))
            || Directory.Exists(Path.Combine(binProbeRoot, "bin", f)))
            || File.Exists(Path.Combine(binProbeRoot, "SDL3.dll"));

        (int cacheFiles, long cacheBytes, int shaderCount, int pipelineCount) = CountCacheMetrics(cacheDir, ct);
        bool hasSaves = dataDir is not null && Directory.Exists(Path.Combine(dataDir, "7952987A", "saves"));
        int modCount = modsDir is not null && Directory.Exists(modsDir)
            ? Directory.EnumerateFiles(modsDir, "*", SearchOption.TopDirectoryOnly).Count()
            : 0;

        (string suggestedId, string kindLabel) = ClassifySource(
            fullSource, binProbeRoot, hasVodkaExe, hasLarpExe, isSplitVodka, catalog);
        string? verTag = DetectVersionTag(fullSource, binProbeRoot);

        return new PortInspection(
            fullSource, companionBin, cacheDir, dataDir, modsDir, shaderReplaceDir,
            suggestedId, kindLabel, hasBinaries, hasRuntimes,
            cacheFiles, cacheBytes, shaderCount, pipelineCount, hasSaves, modCount, verTag);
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

        var ops = new List<(string Src, string Dst, bool MoveFile)>();
        var createdDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (plan.IncludeBinaries)
            QueueBinaries(src.CompanionBinDir ?? src.SourceFolder, fullTarget, targetRuntimeDir, plan.MoveInsteadOfCopy, ops);
        if (plan.IncludeRuntimes)
            QueueRuntimes(src.CompanionBinDir ?? src.SourceFolder, targetRuntimeDir, plan.MoveInsteadOfCopy, ops);
        if (plan.IncludeCache && !string.IsNullOrEmpty(src.CacheDir))
            QueueTree(src.CacheDir, Path.Combine(fullTarget, "cache"), plan.MoveInsteadOfCopy, ops);
        if (plan.IncludeSaves && !string.IsNullOrEmpty(src.DataDir))
            QueueTree(src.DataDir, Path.Combine(fullTarget, "data"), plan.MoveInsteadOfCopy, ops);
        if (plan.IncludeMods && !string.IsNullOrEmpty(src.ModsDir))
            QueueTree(src.ModsDir, Path.Combine(fullTarget, "mods"), plan.MoveInsteadOfCopy, ops);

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
            }

            done++;
            int now = Environment.TickCount;
            if (total > 0 && (done == total || (done % 100 == 0 && (now - lastTick) >= 180)))
            {
                lastTick = now;
                progress?.Report(Math.Clamp((double)done / total, 0.0, 1.0));
            }
        }

        if (!string.IsNullOrWhiteSpace(gameDir) && Directory.Exists(gameDir))
            File.WriteAllText(Path.Combine(fullTarget, "game-dir.txt"), gameDir);

        string tag = string.IsNullOrWhiteSpace(src.DetectedVersionTag) ? "imported" : src.DetectedVersionTag;
        var meta = new
        {
            Id = plan.TargetPort.Id,
            Tag = tag,
            AssetName = $"imported:{Path.GetFileName(src.SourceFolder)}",
            InstalledAtUtc = DateTimeOffset.UtcNow,
        };
        File.WriteAllText(Path.Combine(fullTarget, "installed-runner.json"),
            JsonSerializer.Serialize(meta, new JsonSerializerOptions { WriteIndented = true }));

        progress?.Report(1.0);
        log?.Report($"[import] {done:N0} files ({bytes / 1048576.0:F1} MB) -> {fullTarget}");
        return new PortImportResult(done, bytes, fullTarget);
    }

    private static void TryAddCandidate(List<DetectedPortSource> list, string label, string path, string targetId, string hint)
    {
        try
        {
            if (Directory.Exists(path) && Directory.EnumerateFileSystemEntries(path).Any())
                list.Add(new DetectedPortSource(label, path, targetId, hint));
        }
        catch { }
    }

    private static void TryApplyVodkaConfig(
        string jsonPath,
        ref string? companionBin,
        ref string? cacheDir,
        ref string? dataDir,
        ref string? shaderReplaceDir)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(jsonPath));
            if (!doc.RootElement.TryGetProperty("paths", out JsonElement paths))
                return;
            if (paths.TryGetProperty("larpExe", out JsonElement exeEl) && exeEl.GetString() is string exe && File.Exists(exe))
                companionBin = Path.GetDirectoryName(exe);
            if (paths.TryGetProperty("cacheDir", out JsonElement cEl) && cEl.GetString() is string c && Directory.Exists(c))
                cacheDir = c;
            if (paths.TryGetProperty("dataDir", out JsonElement dEl) && dEl.GetString() is string d && Directory.Exists(d))
                dataDir = d;
            if (paths.TryGetProperty("shaderReplace", out JsonElement srEl) && srEl.GetString() is string sr && Directory.Exists(sr))
                shaderReplaceDir = sr;
        }
        catch { }
    }

    private static (int TotalFiles, long TotalBytes, int Shaders, int Pipelines) CountCacheMetrics(string? cacheDir, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(cacheDir) || !Directory.Exists(cacheDir))
            return (0, 0, 0, 0);

        int total = 0, shaders = 0, pipelines = 0;
        long bytes = 0;
        string shadersSub = Path.Combine(cacheDir, "shaders");
        string pipelinesSub = Path.Combine(cacheDir, "pipelines");

        foreach (string file in Directory.EnumerateFiles(cacheDir, "*", SearchOption.AllDirectories))
        {
            ct.ThrowIfCancellationRequested();
            total++;
            try { bytes += new FileInfo(file).Length; } catch { }
            if (file.StartsWith(shadersSub, StringComparison.OrdinalIgnoreCase)) shaders++;
            else if (file.StartsWith(pipelinesSub, StringComparison.OrdinalIgnoreCase)) pipelines++;
        }

        return (total, bytes, shaders, pipelines);
    }

    private static (string TargetId, string Label) ClassifySource(
        string sourceFolder,
        string binRoot,
        bool hasVodkaExe,
        bool hasLarpExe,
        bool isSplitVodka,
        IReadOnlyList<PortCatalogEntry> catalog)
    {
        string fallbackId = catalog.Count > 0 ? catalog[0].Id : "larpcity-nvidia";
        bool looksAmd = sourceFolder.Contains("amd", StringComparison.OrdinalIgnoreCase)
            || binRoot.Contains("amd", StringComparison.OrdinalIgnoreCase);

        if (hasVodkaExe || isSplitVodka || sourceFolder.Contains("vodka", StringComparison.OrdinalIgnoreCase))
        {
            string id = catalog.Any(r => r.Id == "vodka-nvidia") ? "vodka-nvidia" : fallbackId;
            return (id, isSplitVodka ? "VODKA (Roaming + Local)" : "VODKA");
        }
        if (sourceFolder.Contains("sixmoon", StringComparison.OrdinalIgnoreCase))
        {
            string id = catalog.Any(r => r.Id == "sixmoon-nvidia") ? "sixmoon-nvidia" : fallbackId;
            return (id, "SixMoon");
        }
        if (looksAmd)
        {
            string id = sourceFolder.Contains("iceboerg", StringComparison.OrdinalIgnoreCase)
                && catalog.Any(r => r.Id == "larp-iceboerg") ? "larp-iceboerg" : "larpcity-amd";
            return (id, "LarpCity / AMD");
        }
        if (hasLarpExe)
            return ("larpcity-nvidia", "LarpCity (bin\\larp.exe)");

        return (fallbackId, "Port / Cache");
    }

    private static string? DetectVersionTag(string primary, string secondary)
    {
        foreach (string root in new[] { secondary, primary }.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            string buildTxt = Path.Combine(root, "BUILD.txt");
            if (File.Exists(buildTxt))
            {
                string? line = File.ReadLines(buildTxt).FirstOrDefault();
                Match m = Regex.Match(line ?? "", @"v\d+\.\d+(?:\.\d+)?(?:-[A-Za-z0-9.\-]+)?", RegexOptions.IgnoreCase);
                if (m.Success) return m.Value;
            }
        }
        return null;
    }

    private static string? FindExistingSubdir(string root, params string[] candidates) =>
        candidates.Select(c => Path.Combine(root, c)).FirstOrDefault(Directory.Exists);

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
