using System.IO.Compression;
using System.Net;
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
    public const string DefaultMasterHubUrl = "https://scarlett-hub.onrender.com";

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
            _apiHttp.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");

            _downloadHttp = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
            _downloadHttp.DefaultRequestHeaders.UserAgent.ParseAdd("ScarlettSetup/1.0");
        }
    }

    public async Task<ReleasePackageInfo?> GetReleaseAsync(
        string owner,
        string repo,
        string tagFilter = "",
        bool includePrereleases = false,
        string? hubFallbackUrl = DefaultMasterHubUrl,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(tagFilter) && !includePrereleases)
        {
            try
            {
                using HttpResponseMessage res = await _apiHttp.GetAsync(
                    $"https://api.github.com/repos/{owner}/{repo}/releases/latest", ct);
                if (res.IsSuccessStatusCode)
                {
                    using JsonDocument doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct));
                    return ParseGitHubRelease(doc.RootElement);
                }
                if (res.StatusCode is not (HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests or HttpStatusCode.NotFound))
                    res.EnsureSuccessStatusCode();
            }
            catch (HttpRequestException) { /* try list / hub fallback */ }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested) { }
        }

        try
        {
            using HttpResponseMessage listRes = await _apiHttp.GetAsync(
                $"https://api.github.com/repos/{owner}/{repo}/releases?per_page=15", ct);
            if (listRes.IsSuccessStatusCode)
            {
                using JsonDocument doc = JsonDocument.Parse(await listRes.Content.ReadAsStringAsync(ct));
                if (doc.RootElement.ValueKind == JsonValueKind.Array)
                {
                    foreach (JsonElement rel in doc.RootElement.EnumerateArray())
                    {
                        bool draft = rel.TryGetProperty("draft", out JsonElement dr) && dr.GetBoolean();
                        bool pre = rel.TryGetProperty("prerelease", out JsonElement pr) && pr.GetBoolean();
                        if (draft || (pre && !includePrereleases))
                            continue;

                        string tag = rel.TryGetProperty("tag_name", out JsonElement tg) ? (tg.GetString() ?? "") : "";
                        if (!string.IsNullOrWhiteSpace(tagFilter)
                            && !tag.Contains(tagFilter, StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }
                        return ParseGitHubRelease(rel);
                    }
                }
            }
        }
        catch (HttpRequestException) { }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { }

        if (!string.IsNullOrWhiteSpace(hubFallbackUrl))
        {
            string cleanHub = hubFallbackUrl.Trim().TrimEnd('/');
            try
            {
                using HttpResponseMessage hubRes = await _apiHttp.GetAsync(
                    $"{cleanHub}/api/v1/releases/latest?repo={Uri.EscapeDataString(repo)}", ct);
                if (hubRes.IsSuccessStatusCode)
                {
                    using JsonDocument doc = JsonDocument.Parse(await hubRes.Content.ReadAsStringAsync(ct));
                    return ParseHubRelease(doc.RootElement);
                }
            }
            catch { }
        }

        return null;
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
            throw new InvalidDataException($"Release asset {asset.Name} lacks a verifiable SHA-256 checksum.");

        string tempZip = Path.Combine(Path.GetTempPath(), $"scarlett-setup-{Guid.NewGuid():N}.zip");
        string stageDir = Path.Combine(Path.GetTempPath(), $"scarlett-setup-stage-{Guid.NewGuid():N}");

        try
        {
            await DownloadToFileAsync(asset.Url, tempZip, asset.Size, progress, ct);

            if (asset.Size > 0)
            {
                long actualSize = new FileInfo(tempZip).Length;
                if (actualSize != asset.Size)
                    throw new InvalidDataException($"Unexpected package size for {asset.Name} ({actualSize} vs {asset.Size}).");
            }

            if (!string.IsNullOrWhiteSpace(expectedSha256))
            {
                await using FileStream fs = File.OpenRead(tempZip);
                string actualSha = Convert.ToHexString(await SHA256.HashDataAsync(fs, ct)).ToLowerInvariant();
                if (!actualSha.Equals(expectedSha256.Trim(), StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"SHA-256 verification failed for {asset.Name}.");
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
        var list = ParseAssets(root, "browser_download_url");
        return new ReleasePackageInfo(tag, html, list);
    }

    private static ReleasePackageInfo ParseHubRelease(JsonElement root)
    {
        string tag = root.TryGetProperty("tag", out JsonElement t) ? (t.GetString() ?? "") : "";
        string html = root.TryGetProperty("htmlUrl", out JsonElement hu) ? (hu.GetString() ?? "") : "";
        var list = ParseAssets(root, "url");
        return new ReleasePackageInfo(tag, html, list);
    }

    private static List<ReleaseAssetInfo> ParseAssets(JsonElement root, string urlProp)
    {
        var list = new List<ReleaseAssetInfo>();
        if (!root.TryGetProperty("assets", out JsonElement assets) || assets.ValueKind != JsonValueKind.Array)
            return list;

        foreach (JsonElement a in assets.EnumerateArray())
        {
            string name = a.TryGetProperty("name", out JsonElement nm) ? (nm.GetString() ?? "") : "";
            string url = a.TryGetProperty(urlProp, out JsonElement u) ? (u.GetString() ?? "") : "";
            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(url))
                continue;

            long size = a.TryGetProperty("size", out JsonElement sz) && sz.TryGetInt64(out long s) ? s : 0;
            string? sha = null;
            if (a.TryGetProperty("digest", out JsonElement dg) && dg.GetString() is string ds
                && ds.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
            {
                sha = ds["sha256:".Length..].Trim();
            }
            else if (a.TryGetProperty("sha256", out JsonElement sh) && sh.GetString() is string shStr)
            {
                sha = shStr.Trim();
            }
            list.Add(new ReleaseAssetInfo(name, url, size, sha));
        }

        return list;
    }
}
