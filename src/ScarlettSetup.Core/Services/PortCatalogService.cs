using System.Resources;
using System.Text.Json;
using ScarlettSetup.Core.Models;

namespace ScarlettSetup.Core.Services;

/// <summary>
/// The ports the wizard knows. The list is the launcher's: it is read from there on each start, so a port that
/// moves or disappears does not need a new wizard, and the copy inside is only for when that fails.
/// </summary>
public static class PortCatalogService
{
    public const string CatalogUrl = "https://raw.githubusercontent.com/JAlquezar/ScarlettLauncher/main/catalog/ports.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private sealed class CatalogDocument
    {
        public List<PortCatalogEntry?> Runners { get; set; } = new();
    }

    public static IReadOnlyList<PortCatalogEntry> LoadBuiltInCatalog() => WithRetired(Parse(ReadEmbedded("ports.json")));

    /// <summary>What can be installed from here.</summary>
    public static IReadOnlyList<PortCatalogEntry> Installable(IEnumerable<PortCatalogEntry> catalog) => [.. catalog.Where(p => p.CanInstall)];

    public static async Task<IReadOnlyList<PortCatalogEntry>> LoadWithRemoteAsync(HttpClient? http = null, CancellationToken ct = default)
    {
        using HttpClient? owned = http is null ? new HttpClient { Timeout = TimeSpan.FromSeconds(8) } : null;
        try
        {
            IReadOnlyList<PortCatalogEntry> remote = Parse(await (http ?? owned!).GetStringAsync(CatalogUrl, ct));
            if (Installable(remote).Count > 0) return WithRetired(remote);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException || (ex is TaskCanceledException && !ct.IsCancellationRequested))
        {
            System.Diagnostics.Debug.WriteLine($"[setup] port list not read: {ex.Message}");
        }
        return LoadBuiltInCatalog();
    }

    public static IReadOnlyList<PortCatalogEntry> Parse(string json)
    {
        var list = new List<PortCatalogEntry>();
        foreach (PortCatalogEntry? port in JsonSerializer.Deserialize<CatalogDocument>(json, JsonOptions)?.Runners ?? [])
        {
            if (port is null || string.IsNullOrWhiteSpace(port.Id)) continue;
            string[] paths = [port.Subfolder, port.ExeRelativePath, port.LauncherRelativePath, .. port.PreserveDirs];
            if (!paths.All(StaysInside)) continue;
            port.ExeRelativePath = Native(port.ExeRelativePath);
            port.LauncherRelativePath = Native(port.LauncherRelativePath);
            port.PreserveDirs = [.. port.PreserveDirs.Select(Native)];
            list.Add(port);
        }
        return list;
    }

    private static IReadOnlyList<PortCatalogEntry> WithRetired(IReadOnlyList<PortCatalogEntry> current) =>
        [.. current, .. Parse(ReadEmbedded("retired.json")).Where(r => current.All(c => c.Id != r.Id))];

    /// <summary>The list comes from outside: none of its paths may lead out of the folder of the ports.</summary>
    private static bool StaysInside(string? relative) =>
        relative is not null && !relative.StartsWith('/') && !relative.StartsWith('\\')
        && !relative.Contains(':') && !relative.Split('/', '\\').Contains("..");

    private static string Native(string path) => path.Replace('\\', Path.DirectorySeparatorChar);

    private static string ReadEmbedded(string name)
    {
        using Stream stream = typeof(PortCatalogService).Assembly.GetManifestResourceStream($"ScarlettSetup.Core.catalog.{name}")
            ?? throw new MissingManifestResourceException(name);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
