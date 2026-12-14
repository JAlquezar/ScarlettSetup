using System.Globalization;
using System.Reflection;
using System.Text.Json;

namespace ScarlettSetup.Core.Services;

public static class SetupLocalization
{
    private static readonly Dictionary<string, string> EsStrings = LoadEmbedded("es");
    private static readonly Dictionary<string, string> EnStrings = LoadEmbedded("en");

    public static string CurrentCode { get; private set; } = DetectInitialCode();

    public static void SetLanguage(string code)
    {
        CurrentCode = string.Equals(code, "en", StringComparison.OrdinalIgnoreCase) ? "en" : "es";
    }

    public static string T(string key)
    {
        Dictionary<string, string> active = CurrentCode == "en" ? EnStrings : EsStrings;
        if (active.TryGetValue(key, out string? val) && !string.IsNullOrEmpty(val))
            return val;
        if (EnStrings.TryGetValue(key, out string? fb) && !string.IsNullOrEmpty(fb))
            return fb;
        return key;
    }

    public static string F(string key, params object[] args)
    {
        string fmt = T(key);
        try { return string.Format(CultureInfo.CurrentCulture, fmt, args); }
        catch { return fmt; }
    }

    private static string DetectInitialCode()
    {
        string iso = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        return string.Equals(iso, "es", StringComparison.OrdinalIgnoreCase) ? "es" : "en";
    }

    private static Dictionary<string, string> LoadEmbedded(string code)
    {
        Assembly asm = typeof(SetupLocalization).Assembly;
        string resName = $"ScarlettSetup.Core.locales.{code}.json";
        using Stream? s = asm.GetManifestResourceStream(resName);
        if (s is null)
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        using JsonDocument doc = JsonDocument.Parse(s);
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (doc.RootElement.TryGetProperty("strings", out JsonElement stringsEl) && stringsEl.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty prop in stringsEl.EnumerateObject())
                map[prop.Name] = prop.Value.GetString() ?? "";
        }
        return map;
    }
}
