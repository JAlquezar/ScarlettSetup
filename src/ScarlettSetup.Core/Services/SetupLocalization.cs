using System.Globalization;
using System.Reflection;
using System.Text.Json;

namespace ScarlettSetup.Core.Services;

public static class SetupLocalization
{
    private const string Fallback = "en";

    /// <summary>Every language of the wizard, each one with the name that its own speakers use.</summary>
    public static IReadOnlyList<(string Code, string Name)> Languages { get; } = [("en", "English"), ("es", "Español"), ("pt", "Português")];

    private static readonly Dictionary<string, Dictionary<string, string>> Strings =
        Languages.ToDictionary(language => language.Code, language => LoadEmbedded(language.Code), StringComparer.OrdinalIgnoreCase);

    public static string CurrentCode { get; private set; } = Known(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName);

    public static void SetLanguage(string code) => CurrentCode = Known(code);

    private static string Known(string code) => Strings.ContainsKey(code) ? code.ToLowerInvariant() : Fallback;

    public static string T(string key)
    {
        if (Strings[CurrentCode].TryGetValue(key, out string? val) && !string.IsNullOrEmpty(val))
            return val;
        if (Strings[Fallback].TryGetValue(key, out string? fb) && !string.IsNullOrEmpty(fb))
            return fb;
        return key;
    }

    public static string F(string key, params object[] args)
    {
        string fmt = T(key);
        try { return string.Format(CultureInfo.CurrentCulture, fmt, args); }
        catch { return fmt; }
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
