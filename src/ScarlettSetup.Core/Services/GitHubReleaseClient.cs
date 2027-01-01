using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using ScarlettSetup.Core.Models;

namespace ScarlettSetup.Core.Services;

public sealed record ReleaseAssetInfo(
    string Name,
    string Url,
    long Size,
    string? Sha256);

public sealed record ReleasePackageInfo(
    string Tag,
    string HtmlUrl,
    IReadOnlyList<ReleaseAssetInfo> Assets,
    bool Prerelease = false,
    DateTimeOffset Published = default);

public sealed class GitHubReleaseClient
{
    private readonly HttpClient _apiHttp;
    private readonly HttpClient _downloadHttp;

    public GitHubReleaseClient(HttpClient? customClient = null)
    {
        if (customClient is not null)
        {
            _apiHttp = customClient;
            _downloadHttp = customClient;
        }
        else
        {
            _apiHttp = new HttpClient { Timeout = TimeSpan.FromSeconds(25) };
            _apiHttp.DefaultRequestHeaders.UserAgent.ParseAdd("ScarlettSetup/1.0");

            _downloadHttp = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
            _downloadHttp.DefaultRequestHeaders.UserAgent.ParseAdd("ScarlettSetup/1.0");
        }
    }

    /// <summary>
    /// The last release, from GitHub and from nowhere else: what it says is installed and run.
    /// Null when GitHub cannot be asked or has none.
    /// </summary>
    public async Task<ReleasePackageInfo?> GetReleaseAsync(string owner, string repo, CancellationToken ct = default) =>
        await AskAsync(() => FromApiAsync(owner, repo, ct), ct) ?? await AskAsync(() => FromPageAsync(owner, repo, ct), ct);

    private static async Task<ReleasePackageInfo?> AskAsync(Func<Task<ReleasePackageInfo?>> ask, CancellationToken ct)
    {
        try
        {
            return await ask();
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException || (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            return null;
        }
    }

    private async Task<ReleasePackageInfo?> FromApiAsync(string owner, string repo, CancellationToken ct)
    {
        using var ask = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{owner}/{repo}/releases/latest");
        ask.Headers.Accept.ParseAdd("application/vnd.github+json");
        using HttpResponseMessage res = await _apiHttp.SendAsync(ask, ct);
        if (!res.IsSuccessStatusCode)
            return null;
        using JsonDocument doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct));
        return ParseGitHubRelease(doc.RootElement);
    }

    /// <summary>
    /// The API answers 60 times an hour to everyone behind the same connection. The page of the last release has no
    /// such limit: the address it leads to says the version, and the names of our files come from it.
    /// </summary>
    private async Task<ReleasePackageInfo?> FromPageAsync(string owner, string repo, CancellationToken ct)
    {
        string site = $"https://github.com/{owner}/{repo}/releases";
        using var ask = new HttpRequestMessage(HttpMethod.Head, $"{site}/latest");
        using HttpResponseMessage res = await _apiHttp.SendAsync(ask, ct);
        string page = res.RequestMessage?.RequestUri?.AbsoluteUri ?? "";
        Match m = Regex.Match(page, $@"^{Regex.Escape(site)}/tag/(v\d+\.\d+\.\d+)$", RegexOptions.IgnoreCase);
        if (!res.IsSuccessStatusCode || !m.Success)
            return null;

        string tag = m.Groups[1].Value;
        ReleaseAssetInfo File(string name) => new(name, $"{site}/download/{tag}/{name}", 0, null);
        return new ReleasePackageInfo(tag, page, [File($"{repo}-{tag}-win-x64.zip"), File("SHA256SUMS.txt")]);
    }

    public static ReleaseAssetInfo? SelectBestZipAsset(
        IReadOnlyList<ReleaseAssetInfo> assets,
        string preferredPattern = "",
        string secondaryPattern = "")
    {
        var zips = assets
            .Where(a => a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (zips.Count == 0)
            return null;

        if (!string.IsNullOrWhiteSpace(preferredPattern))
        {
            ReleaseAssetInfo? match = zips.FirstOrDefault(a =>
                a.Name.Contains(preferredPattern, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
                return match;
        }

        if (!string.IsNullOrWhiteSpace(secondaryPattern))
        {
            ReleaseAssetInfo? match = zips.FirstOrDefault(a =>
                a.Name.Contains(secondaryPattern, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
                return match;
        }

        return zips.FirstOrDefault(a => a.Name.Contains("win-x64", StringComparison.OrdinalIgnoreCase))
            ?? zips.FirstOrDefault(a => a.Name.Contains("win64", StringComparison.OrdinalIgnoreCase))
            ?? zips[0];
    }

    public async Task<string?> ResolveExpectedSha256Async(
        ReleasePackageInfo release,
        ReleaseAssetInfo targetAsset,
        CancellationToken ct = default)
    {
        if (targetAsset.Sha256 is { Length: 64 } direct)
            return direct;

        ReleaseAssetInfo? sumsAsset = release.Assets.FirstOrDefault(a =>
            a.Name.Equals("SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase));
        if (sumsAsset is null)
            return null;

        try
        {
            string txt = await _apiHttp.GetStringAsync(sumsAsset.Url, ct);
            foreach (string rawLine in txt.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                Match m = Regex.Match(rawLine, @"^([0-9a-fA-F]{64})\s+\*?(.+)$");
                if (!m.Success)
                    continue;
                string fileName = Path.GetFileName(m.Groups[2].Value.Trim());
                if (fileName.Equals(targetAsset.Name, StringComparison.OrdinalIgnoreCase))
                    return m.Groups[1].Value.ToLowerInvariant();
            }
        }
        catch { }
        return null;
    }

    public async Task DownloadAndExtractZipAsync(
        ReleaseAssetInfo asset,
        string destinationDir,
        string? expectedSha256,
        bool requireSha256,
        IProgress<double>? progress = null,
        CancellationToken ct = default)
    {
        if (requireSha256 && string.IsNullOrWhiteSpace(expectedSha256))
            throw new InvalidDataException(SetupLocalization.F("err.no_checksum_fmt", asset.Name));

        string tempZip = Path.Combine(Path.GetTempPath(), $"scarlett-setup-{Guid.NewGuid():N}.zip");
        string stageDir = Path.Combine(Path.GetTempPath(), $"scarlett-setup-stage-{Guid.NewGuid():N}");

        try
        {
            await DownloadToFileAsync(asset.Url, tempZip, asset.Size, progress, ct);

            if (asset.Size > 0)
            {
                long actualSize = new FileInfo(tempZip).Length;
                if (actualSize != asset.Size)
                    throw new InvalidDataException(SetupLocalization.F("err.size_fmt", asset.Name));
            }

            if (!string.IsNullOrWhiteSpace(expectedSha256))
            {
                await using FileStream fs = File.OpenRead(tempZip);
                string actualSha = Convert.ToHexString(await SHA256.HashDataAsync(fs, ct)).ToLowerInvariant();
                if (!actualSha.Equals(expectedSha256.Trim(), StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException(SetupLocalization.F("err.checksum_fmt", asset.Name));
            }

            Directory.CreateDirectory(stageDir);
            ExtractZipSafely(tempZip, stageDir);

            string payloadRoot = UnwrapSingleTopDirectory(stageDir);
            CopyTree(payloadRoot, destinationDir);
        }
        finally
        {
            try { if (File.Exists(tempZip)) File.Delete(tempZip); } catch { }
            try { if (Directory.Exists(stageDir)) Directory.Delete(stageDir, recursive: true); } catch { }
        }
    }

    public static void ExtractZipSafely(string zipPath, string stageDir)
    {
        string root = Path.GetFullPath(stageDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;

        using ZipArchive archive = ZipFile.OpenRead(zipPath);
        foreach (ZipArchiveEntry entry in archive.Entries)
        {
            string target = Path.GetFullPath(Path.Combine(stageDir, entry.FullName));
            if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase)
                && !target.Equals(root.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"Blocked unsafe zip entry path: {entry.FullName}");
            }

            if (string.IsNullOrEmpty(entry.Name))
            {
                Directory.CreateDirectory(target);
                continue;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            entry.ExtractToFile(target, overwrite: true);
        }
    }

    private static string UnwrapSingleTopDirectory(string stageDir)
    {
        string[] topFiles = Directory.GetFiles(stageDir);
        string[] topDirs = Directory.GetDirectories(stageDir);
        if (topFiles.Length == 0 && topDirs.Length == 1)
            return topDirs[0];
        return stageDir;
    }

    private static void CopyTree(string sourceDir, string destinationDir)
    {
        Directory.CreateDirectory(destinationDir);
        foreach (string srcFile in Directory.EnumerateFiles(sourceDir, "*", SearchOption.AllDirectories))
        {
            string rel = Path.GetRelativePath(sourceDir, srcFile);
            string dst = Path.Combine(destinationDir, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
            File.Copy(srcFile, dst, overwrite: true);
        }
    }

    private async Task DownloadToFileAsync(
        string url,
        string filePath,
        long knownTotalBytes,
        IProgress<double>? progress,
        CancellationToken ct)
    {
        using HttpResponseMessage res = await _downloadHttp.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        res.EnsureSuccessStatusCode();

        long total = res.Content.Headers.ContentLength ?? knownTotalBytes;
        await using Stream src = await res.Content.ReadAsStreamAsync(ct);
        await using FileStream dst = new(filePath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);

        byte[] buffer = new byte[81920];
        long downloaded = 0;
        int read;
        while ((read = await src.ReadAsync(buffer, ct)) > 0)
        {
            await dst.WriteAsync(buffer.AsMemory(0, read), ct);
            downloaded += read;
            if (total > 0)
                progress?.Report(Math.Clamp((double)downloaded / total, 0.0, 1.0));
        }

        if (total <= 0)
            progress?.Report(1.0);
    }

    private static ReleasePackageInfo ParseGitHubRelease(JsonElement root)
    {
        string tag = root.TryGetProperty("tag_name", out JsonElement t) ? (t.GetString() ?? "") : "";
        string html = root.TryGetProperty("html_url", out JsonElement hu) ? (hu.GetString() ?? "") : "";
        var list = ParseAssets(root);
        return new ReleasePackageInfo(tag, html, list);
    }

    private static List<ReleaseAssetInfo> ParseAssets(JsonElement root)
    {
        var list = new List<ReleaseAssetInfo>();
        if (!root.TryGetProperty("assets", out JsonElement assets) || assets.ValueKind != JsonValueKind.Array)
            return list;

        foreach (JsonElement a in assets.EnumerateArray())
        {
            string name = a.TryGetProperty("name", out JsonElement nm) ? (nm.GetString() ?? "") : "";
            string url = a.TryGetProperty("browser_download_url", out JsonElement u) ? (u.GetString() ?? "") : "";
            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(url))
                continue;

            long size = a.TryGetProperty("size", out JsonElement sz) && sz.TryGetInt64(out long s) ? s : 0;
            string? sha = null;
            if (a.TryGetProperty("digest", out JsonElement dg) && dg.GetString() is string ds
                && ds.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
            {
                sha = ds["sha256:".Length..].Trim();
            }
            list.Add(new ReleaseAssetInfo(name, url, size, sha));
        }

        return list;
    }
}
