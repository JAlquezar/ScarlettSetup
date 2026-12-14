using System.Reflection;
using System.Text.Json;
using ScarlettSetup.Core.Models;

namespace ScarlettSetup.Core.Services;

public static class PortCatalogService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    public static IReadOnlyList<PortCatalogEntry> LoadBuiltInCatalog()
    {
        Assembly asm = typeof(PortCatalogService).Assembly;
        using Stream? s = asm.GetManifestResourceStream("ScarlettSetup.Core.catalog.runners.json");
        if (s is null)
            return Array.Empty<PortCatalogEntry>();

        using JsonDocument doc = JsonDocument.Parse(s);
        if (!doc.RootElement.TryGetProperty("runners", out JsonElement arr) || arr.ValueKind != JsonValueKind.Array)
            return Array.Empty<PortCatalogEntry>();

        var list = JsonSerializer.Deserialize<List<PortCatalogEntry>>(arr.GetRawText(), JsonOptions);
        return list ?? new List<PortCatalogEntry>();
    }

    public static async Task<IReadOnlyList<PortCatalogEntry>> LoadWithRemoteAsync(
        HttpClient? http = null,
        CancellationToken ct = default)
    {
        IReadOnlyList<PortCatalogEntry> builtIn = LoadBuiltInCatalog();
        try
        {
            using HttpClient? owned = http is null ? new HttpClient { Timeout = TimeSpan.FromSeconds(8) } : null;
            HttpClient client = http ?? owned!;
            client.DefaultRequestHeaders.UserAgent.TryParseAdd("ScarlettSetup/1.0");
            using HttpResponseMessage res = await client.GetAsync(
                "https://raw.githubusercontent.com/JAlquezar/ScarlettLauncher/main/catalog/runners.json", ct);
            if (!res.IsSuccessStatusCode)
                return builtIn;

            using JsonDocument doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct));
            if (!doc.RootElement.TryGetProperty("runners", out JsonElement arr) || arr.ValueKind != JsonValueKind.Array)
                return builtIn;

            List<PortCatalogEntry>? remote = JsonSerializer.Deserialize<List<PortCatalogEntry>>(arr.GetRawText(), JsonOptions);
            return remote is { Count: > 0 } ? remote : builtIn;
        }
        catch
        {
            return builtIn;
        }
    }
}
