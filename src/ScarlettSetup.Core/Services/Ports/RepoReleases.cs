using System.Globalization;
using System.Net;
using System.Text.Json;

namespace ScarlettSetup.Core.Services.Ports;

/// <summary>The place of a port did not give an answer that is of use. The message is for the player.</summary>
public sealed class PortUnavailableException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>The releases of a repository on any of the sites ports live on, newest first.</summary>
public sealed class RepoReleases(HttpClient http)
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(25);

    /// <summary>Radicle seeds that serve any public project. They fail at times, so one is not enough.</summary>
    private static readonly string[] RadicleSeeds = ["iris.radicle.network", "oak.radicle.garden", "seed.radicle.garden", "rosa.radicle.network"];

    public async Task<IReadOnlyList<ReleasePackageInfo>> ListAsync(RepoSource source, CancellationToken ct)
    {
        PortUnavailableException? last = null;
        foreach (string url in Addresses(source))
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(Patience);
            try
            {
                using JsonDocument doc = JsonDocument.Parse(source.Kind == RepoHostKind.Radicle
                    ? await AskRadicleAsync(url, limit.Token)
                    : await http.GetStringAsync(url, limit.Token));
                return Read(source.Kind, doc.RootElement);
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException || (ex is OperationCanceledException && !ct.IsCancellationRequested))
            {
                last = new PortUnavailableException(SetupLocalization.F(Reason(ex), source.SiteLabel), ex);
            }
        }
        throw last!;
    }

    private static string Reason(Exception ex) => (ex as HttpRequestException)?.StatusCode switch
    {
        HttpStatusCode.NotFound or HttpStatusCode.Gone or HttpStatusCode.UnavailableForLegalReasons => "port.err_gone_fmt",
        HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests => "port.err_limit_fmt",
        _ => "port.err_offline_fmt",
    };

    private static IEnumerable<string> Addresses(RepoSource source) => source.Kind switch
    {
        RepoHostKind.GitHub => [$"https://api.github.com/repos/{source.Owner}/{source.Name}/releases?per_page=30"],
        RepoHostKind.GitLab => [$"https://{source.Host}/api/v4/projects/{Uri.EscapeDataString($"{source.Owner}/{source.Name}")}/releases?per_page=30"],
        RepoHostKind.Forgejo => [$"https://{source.Host}{source.BasePath}/api/v1/repos/{source.Owner}/{source.Name}/releases?limit=30"],
        _ => RadicleSeeds.Prepend(source.Host).Distinct().Select(seed => $"https://{seed}/api/v1/repos/rad:{source.Name}"),
    };

    /// <summary>The list does not say who may publish. The project does, in its delegates.</summary>
    private async Task<string> AskRadicleAsync(string project, CancellationToken ct)
    {
        using JsonDocument about = JsonDocument.Parse(await http.GetStringAsync(project, ct));
        string releases = await http.GetStringAsync(project + "/releases", ct);
        string delegates = about.RootElement.TryGetProperty("delegates", out JsonElement list) ? list.GetRawText() : "[]";
        return $"{{\"delegates\":{delegates},\"releases\":{releases}}}";
    }

    public static IReadOnlyList<ReleasePackageInfo> Read(RepoHostKind kind, JsonElement root)
    {
        HashSet<string> delegates = [.. Items(root, "delegates").Select(d => Text(d, "id")).Where(id => id.Length > 0)];
        IEnumerable<JsonElement> items = kind == RepoHostKind.Radicle ? Items(root, "releases")
            : root.ValueKind == JsonValueKind.Array ? root.EnumerateArray() : [];
        return [.. items
            .Where(item => item.ValueKind == JsonValueKind.Object)
            .Select(item => kind switch
            {
                RepoHostKind.GitLab => FromGitLab(item),
                RepoHostKind.Radicle => FromRadicle(item, delegates),
                _ => FromGitHubLike(item),
            })
            .OfType<ReleasePackageInfo>()
            .Where(r => r.Tag.Length > 0)
            .OrderByDescending(r => r.Published)];
    }

    /// <summary>GitHub, and also Forgejo and Gitea, which answer the same.</summary>
    private static ReleasePackageInfo? FromGitHubLike(JsonElement root)
    {
        if (Flag(root, "draft")) return null;
        var assets = Items(root, "assets").Select(a => Asset(Text(a, "name"), Text(a, "browser_download_url"), Number(a, "size"), Text(a, "digest")));
        return new ReleasePackageInfo(Text(root, "tag_name"), Text(root, "html_url"), [.. assets.OfType<ReleaseAssetInfo>()],
            Flag(root, "prerelease"), Date(root, "published_at"));
    }

    private static ReleasePackageInfo FromGitLab(JsonElement root)
    {
        IEnumerable<JsonElement> links = root.TryGetProperty("assets", out JsonElement box) ? Items(box, "links") : [];
        var assets = links.Select(l => Asset(Text(l, "name"), Text(l, "direct_asset_url") is { Length: > 0 } direct ? direct : Text(l, "url"), 0, ""));
        return new ReleasePackageInfo(Text(root, "tag_name"), "", [.. assets.OfType<ReleaseAssetInfo>()],
            Flag(root, "upcoming_release"), Date(root, "released_at"));
    }

    /// <summary>
    /// In Radicle anyone can add a release to a project they host, so only what its own delegates publish counts.
    /// A file without a web address can only be had with their program.
    /// </summary>
    private static ReleasePackageInfo? FromRadicle(JsonElement root, HashSet<string> delegates)
    {
        string creator = Identity(root, "creator");
        if (!delegates.Contains(creator)) return null;
        var assets = Items(root, "artifacts")
            .Where(a => Identity(a, "author") == creator && !Items(a, "redactions").Any())
            .Select(a => Asset(Text(a, "name"),
                Items(a, "locations").Where(l => Identity(l, "user") == creator).Select(l => Text(l, "url"))
                    .FirstOrDefault(u => u.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) ?? "",
                a.TryGetProperty("metadata", out JsonElement meta) ? Number(meta, "sizeBytes") : 0, ""));
        return new ReleasePackageInfo(Text(root, "tagName"), "", [.. assets.OfType<ReleaseAssetInfo>()], false,
            DateTimeOffset.FromUnixTimeSeconds(Math.Clamp(Number(root, "createdAt"), 0, 253402300799)));
    }

    private static ReleaseAssetInfo? Asset(string name, string url, long size, string digest) =>
        name.Length == 0 || !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? null
            : new ReleaseAssetInfo(name, url, size,
                digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) ? digest["sha256:".Length..].Trim() : null);

    private static IEnumerable<JsonElement> Items(JsonElement root, string name) =>
        root.ValueKind == JsonValueKind.Object && root.TryGetProperty(name, out JsonElement list) && list.ValueKind == JsonValueKind.Array
            ? list.EnumerateArray() : [];

    private static string Text(JsonElement root, string name) =>
        root.ValueKind == JsonValueKind.Object && root.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? "" : "";

    private static string Identity(JsonElement root, string name) =>
        root.ValueKind == JsonValueKind.Object && root.TryGetProperty(name, out JsonElement who) ? Text(who, "id") : "";

    private static long Number(JsonElement root, string name) =>
        root.ValueKind == JsonValueKind.Object && root.TryGetProperty(name, out JsonElement value)
        && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out long number) ? number : 0;

    private static bool Flag(JsonElement root, string name) =>
        root.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.True;

    private static DateTimeOffset Date(JsonElement root, string name) =>
        DateTimeOffset.TryParse(Text(root, name), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset date)
            ? date : DateTimeOffset.MinValue;
}
