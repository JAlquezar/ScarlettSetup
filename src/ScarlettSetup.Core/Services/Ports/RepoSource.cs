using System.Text.RegularExpressions;

namespace ScarlettSetup.Core.Services.Ports;

public enum RepoHostKind { GitHub, Forgejo, GitLab, Radicle }

/// <summary>
/// Where a port is published. Reads the forms the launcher's list uses: <c>owner/repo</c> (GitHub),
/// <c>host/owner/repo</c>, a page address, and <c>rad:id@seed</c>.
/// </summary>
public sealed record RepoSource(RepoHostKind Kind, string Host, string BasePath, string Owner, string Name)
{
    public const string DefaultRadicleSeed = "iris.radicle.network";

    private static readonly Regex HostRegex = new(
        @"^(?=.{4,253}$)(?:[a-z0-9](?:[a-z0-9\-]{0,61}[a-z0-9])?\.)+[a-z][a-z0-9\-]{1,62}$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex SegmentRegex = new(@"^[A-Za-z0-9._\-]{1,100}$", RegexOptions.CultureInvariant);
    private static readonly Regex RadicleRegex = new(
        @"^rad:(?<id>z[1-9A-HJ-NP-Za-km-z]{20,60})(?:@(?<seed>[A-Za-z0-9.\-]+))?$", RegexOptions.CultureInvariant);

    /// <summary>The name of the site, for people.</summary>
    public string SiteLabel => Kind switch
    {
        RepoHostKind.GitHub => "GitHub",
        RepoHostKind.Radicle => "Radicle",
        _ => Host,
    };

    public static RepoSource? Parse(string? text)
    {
        string raw = (text ?? "").Trim().TrimEnd('/');
        if (raw.Length is 0 or > 400) return null;
        if (raw.StartsWith("rad:", StringComparison.Ordinal)) return ParseRadicle(raw);
        if (raw.Contains("://", StringComparison.Ordinal))
        {
            if (!raw.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return null;
            raw = raw["https://".Length..];
        }

        List<string> parts = [.. raw.Split('/', StringSplitOptions.RemoveEmptyEntries)];
        if (parts.Count == 2) parts.Insert(0, "github.com");
        if (parts.Count < 3 || !IsPublicHost(parts[0])) return null;
        string host = parts[0].ToLowerInvariant();
        List<string> path = parts.GetRange(1, parts.Count - 1);
        if (path.Any(p => !SegmentRegex.IsMatch(p) || p is "." or "..")) return null;

        if (host == "github.com") return path.Count == 2 ? new RepoSource(RepoHostKind.GitHub, host, "", path[0], path[1]) : null;
        if (host == "gitlab.com" || host.StartsWith("gitlab.", StringComparison.Ordinal))
            return new RepoSource(RepoHostKind.GitLab, host, "", string.Join('/', path.SkipLast(1)), path[^1]);
        return new RepoSource(RepoHostKind.Forgejo, host, string.Concat(path.SkipLast(2).Select(p => "/" + p)), path[^2], path[^1]);
    }

    private static RepoSource? ParseRadicle(string raw)
    {
        Match match = RadicleRegex.Match(raw);
        if (!match.Success) return null;
        string seed = match.Groups["seed"].Success ? match.Groups["seed"].Value.ToLowerInvariant() : DefaultRadicleSeed;
        return IsPublicHost(seed) ? new RepoSource(RepoHostKind.Radicle, seed, "", "", match.Groups["id"].Value) : null;
    }

    /// <summary>The list comes from outside: an address in it must never lead to this PC or its network.</summary>
    private static bool IsPublicHost(string host) =>
        HostRegex.IsMatch(host) && !new[] { ".local", ".localhost", ".internal", ".lan" }
            .Any(end => host.EndsWith(end, StringComparison.OrdinalIgnoreCase));
}
