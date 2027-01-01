using System.Text.Json;
using System.Text.RegularExpressions;
using ScarlettSetup.Core.Models;

namespace ScarlettSetup.Core.Services.Ports;

/// <summary>
/// Installs a port in the folder the launcher reads, with the same layout and the same mark. Everything is prepared
/// beside it and moved at the end, so a port that could not be finished does not look installed.
/// </summary>
public sealed class PortInstaller
{
    private readonly HttpClient _http;
    private readonly RepoReleases _releases;
    private readonly PortDownloader _downloader;

    public PortInstaller(HttpClient? http = null, TimeSpan? retryPause = null)
    {
        _http = http ?? CreateClient();
        _releases = new RepoReleases(_http);
        _downloader = new PortDownloader(_http, retryPause);
    }

    private static HttpClient CreateClient()
    {
        var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        string version = typeof(PortInstaller).Assembly.GetName().Version?.ToString(3) ?? "1.1.0";
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"ScarlettSetup/{version}");
        return http;
    }

    /// <summary>The newest version this PC can install, from the first of its places that has one.</summary>
    public async Task<(ReleasePackageInfo Release, ReleaseAssetInfo Asset)> FindAsync(PortCatalogEntry port, CancellationToken ct)
    {
        PortUnavailableException? last = null;
        foreach (RepoSource source in port.Mirrors.Prepend(port.Source).Select(RepoSource.Parse).OfType<RepoSource>())
        {
            try
            {
                foreach (ReleasePackageInfo release in await _releases.ListAsync(source, ct))
                    if ((port.IncludePrereleases || !release.Prerelease)
                        && release.Tag.Contains(port.TagFilter, StringComparison.OrdinalIgnoreCase)
                        && release.Assets.FirstOrDefault(a => Regex.IsMatch(a.Name, port.AssetRegex, RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1))) is { } asset)
                        return (release, asset);
            }
            catch (PortUnavailableException ex)
            {
                last = ex;
            }
        }
        throw last ?? new PortUnavailableException(SetupLocalization.T("port.err_no_package"));
    }

    /// <summary>Returns the folder of the port.</summary>
    public async Task<string> InstallAsync(
        PortCatalogEntry port, string portsDir, string gameDir, GpuVendor gpu,
        IProgress<double>? progress = null, IProgress<string>? log = null, CancellationToken ct = default)
    {
        if (!port.CanInstall) throw new PortUnavailableException(SetupLocalization.T("port.err_no_package"));
        (ReleasePackageInfo release, ReleaseAssetInfo asset) = await FindAsync(port, ct);
        Directory.CreateDirectory(portsDir);
        EnsureRoom(portsDir, asset);

        string target = Path.Combine(portsDir, port.FolderName);
        string prepared = Path.Combine(portsDir, $".{port.FolderName}-{Guid.NewGuid().ToString("N")[..8]}");
        string download = Path.Combine(Path.GetTempPath(), $"scarlett-port-{Guid.NewGuid():N}");
        try
        {
            log?.Report($"[setup] Downloading {port.Name} {release.Tag} ({asset.Name}, {asset.Size / 1048576.0:F1} MB)...");
            await DownloadAsync(asset, download, new Part(progress, 0, 0.8), ct);
            bool checkedSha = await PortPackage.VerifyAsync(asset, download, () => PublishedShaAsync(release, asset, ct), ct);
            log?.Report(checkedSha ? "[setup] SHA-256 verified" : "[setup] size verified; its author publishes no SHA-256");

            await Task.Run(() =>
            {
                Directory.CreateDirectory(prepared);
                if (asset.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) PortPackage.PlaceProgram(port, download, asset.Name, prepared);
                else PortPackage.Extract(download, prepared, port.Program, ct);
            }, ct);
            await PortPackage.RunLibraryScriptAsync(prepared, log, ct);
            await PortRuntimes.AddMissingAsync(port, prepared, gpu, _downloader, new Part(progress, 0.8, 1), log, ct);
            EnsureProgram(port, prepared, asset);

            ct.ThrowIfCancellationRequested();
            await Task.Run(() => PortPackage.MoveInto(prepared, target, port.PreserveDirs), CancellationToken.None);
            WriteMarks(port, target, release.Tag, asset.Name, gameDir);
            progress?.Report(1);
            log?.Report($"[setup] {port.Name} {release.Tag} -> {target}");
            return target;
        }
        finally
        {
            Discard(download, prepared, log);
        }
    }

    private async Task DownloadAsync(ReleaseAssetInfo asset, string file, IProgress<double> progress, CancellationToken ct)
    {
        try
        {
            await _downloader.DownloadAsync(asset.Url, asset.Size, file, progress, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or HttpIOException || (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            throw new PortUnavailableException(SetupLocalization.F("port.err_offline_fmt", new Uri(asset.Url).Host), ex);
        }
    }

    /// <summary>A leftover that an antivirus holds open is not worth losing an installed port over.</summary>
    private static void Discard(string download, string prepared, IProgress<string>? log)
    {
        try
        {
            File.Delete(download);
            if (Directory.Exists(prepared)) Directory.Delete(prepared, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log?.Report($"[setup] temporary files left behind: {ex.Message}");
        }
    }

    /// <summary>What the launcher reads to know which port and which version is in a folder, and where the game is.</summary>
    public static void WriteMarks(PortCatalogEntry port, string folder, string tag, string assetName, string? gameDir)
    {
        File.WriteAllText(Path.Combine(folder, "installed-runner.json"), JsonSerializer.Serialize(
            new { port.Id, Tag = tag, AssetName = assetName, InstalledAtUtc = DateTimeOffset.UtcNow },
            new JsonSerializerOptions { WriteIndented = true }));
        if (port.IsLarpCompatible && !string.IsNullOrWhiteSpace(gameDir) && Directory.Exists(gameDir))
            File.WriteAllText(Path.Combine(folder, "game-dir.txt"), gameDir);
    }

    private async Task<string?> PublishedShaAsync(ReleasePackageInfo release, ReleaseAssetInfo asset, CancellationToken ct)
    {
        if (asset.Sha256 is { Length: 64 }) return asset.Sha256;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(60));
        foreach (ReleaseAssetInfo list in release.Assets)
        {
            bool own = list.Name.Equals(asset.Name + ".sha256", StringComparison.OrdinalIgnoreCase);
            if (!own && !Regex.IsMatch(list.Name, @"^SHA256SUMS(\.txt)?$", RegexOptions.IgnoreCase)) continue;
            if (PortPackage.FindSha(await _http.GetStringAsync(list.Url, limit.Token), asset.Name, own) is { } sha) return sha;
        }
        return null;
    }

    private static void EnsureProgram(PortCatalogEntry port, string folder, ReleaseAssetInfo asset)
    {
        if (port.Program.Length > 0 && !File.Exists(Path.Combine(folder, port.Program)))
            throw new InvalidDataException(SetupLocalization.F("port.err_layout_fmt", asset.Name, port.Program));
    }

    /// <summary>It needs the download, what is inside, and room for the shaders it makes the first time.</summary>
    private static void EnsureRoom(string portsDir, ReleaseAssetInfo asset)
    {
        string root = Path.GetPathRoot(Path.GetFullPath(portsDir)) ?? "";
        long needed = asset.Size * 3 + 512L * 1024 * 1024, free;
        try
        {
            free = new DriveInfo(root).AvailableFreeSpace;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
        {
            return;
        }
        if (free < needed)
            throw new IOException(SetupLocalization.F("port.err_room_fmt", root, $"{needed / 1073741824.0:F1}", $"{free / 1073741824.0:F1}"));
    }

    /// <summary>One stretch of a longer bar.</summary>
    private sealed class Part(IProgress<double>? whole, double from, double to) : IProgress<double>
    {
        public void Report(double value) => whole?.Report(from + Math.Clamp(value, 0, 1) * (to - from));
    }
}
