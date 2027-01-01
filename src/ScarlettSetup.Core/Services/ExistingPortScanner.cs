using System.Text.Json;
using System.Text.RegularExpressions;
using ScarlettSetup.Core.Models;

namespace ScarlettSetup.Core.Services;

public static partial class ExistingPortScanner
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
        // The program says which port it is. "launch.exe" is a name any port could use.
        PortCatalogEntry? known = catalog.Where(p => !p.Retired).FirstOrDefault(p =>
            (p.ExeRelativePath.Length > 0 && File.Exists(Path.Combine(binRoot, p.ExeRelativePath)))
            || (p.LauncherRelativePath is { Length: > 0 } and not "launch.exe" && File.Exists(Path.Combine(binRoot, p.LauncherRelativePath))));
        if (known is not null) return (known.Id, known.Name);

        bool looksAmd = sourceFolder.Contains("amd", StringComparison.OrdinalIgnoreCase)
            || binRoot.Contains("amd", StringComparison.OrdinalIgnoreCase);

        if (hasVodkaExe || isSplitVodka || sourceFolder.Contains("vodka", StringComparison.OrdinalIgnoreCase))
            return ("vodka-nvidia", isSplitVodka ? "VODKA (Roaming + Local)" : "VODKA");
        if (sourceFolder.Contains("sixmoon", StringComparison.OrdinalIgnoreCase))
            return ("sixmoon-nvidia", "SixMoon");
        if (looksAmd)
            return (sourceFolder.Contains("iceboerg", StringComparison.OrdinalIgnoreCase) ? "larp-iceboerg" : "larpcity-amd", "LarpCity / AMD");
        if (hasLarpExe)
            return ("larpcity-nvidia", "LarpCity (bin\\larp.exe)");

        return ("", "Port / Cache");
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
}
