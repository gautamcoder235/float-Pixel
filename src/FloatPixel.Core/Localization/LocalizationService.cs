using System.Globalization;
using System.Reflection;
using System.Text.Json;

namespace FloatPixel.Core.Localization;

public sealed class LocalizationService
{
    private static readonly string[] SupportedCodes =
    [
        "en", "ar", "cs", "de", "es", "fr", "hi", "id", "it", "ja",
        "ko", "nl", "pl", "pt-BR", "ru", "th", "tr", "uk", "vi", "zh-Hans", "zh-Hant"
    ];

    private Dictionary<string, string> _fallback = new(StringComparer.Ordinal);
    private Dictionary<string, string> _active = new(StringComparer.Ordinal);

    public IReadOnlyList<string> AvailableLanguages => SupportedCodes;
    public string CurrentLanguage { get; private set; } = "en";

    public void Initialize(Assembly resourceAssembly, string configuredLanguage)
    {
        _fallback = LoadResourceDictionary(resourceAssembly, "en");
        SetLanguage(resourceAssembly, configuredLanguage);
    }

    public void SetLanguage(Assembly resourceAssembly, string configuredLanguage)
    {
        var resolved = ResolveLanguageCode(configuredLanguage);
        CurrentLanguage = resolved;
        _active = resolved == "en"
            ? _fallback
            : LoadResourceDictionary(resourceAssembly, resolved);
    }

    public string T(string key, params object[] args)
    {
        if (_active.TryGetValue(key, out var value) || _fallback.TryGetValue(key, out value))
        {
            return args.Length > 0 ? string.Format(CultureInfo.CurrentCulture, value, args) : value;
        }
        return args.Length > 0 ? string.Format(CultureInfo.CurrentCulture, key, args) : key;
    }

    private static string ResolveLanguageCode(string configured)
    {
        if (!string.IsNullOrWhiteSpace(configured) &&
            !string.Equals(configured, "auto", StringComparison.OrdinalIgnoreCase))
        {
            var match = SupportedCodes.FirstOrDefault(c => string.Equals(c, configured, StringComparison.OrdinalIgnoreCase));
            if (match is not null) return match;
        }

        var ui = CultureInfo.CurrentUICulture;
        if (SupportedCodes.Contains(ui.Name, StringComparer.OrdinalIgnoreCase))
            return SupportedCodes.First(c => string.Equals(c, ui.Name, StringComparison.OrdinalIgnoreCase));

        if (ui.TwoLetterISOLanguageName.Equals("zh", StringComparison.OrdinalIgnoreCase))
            return ui.Name.Contains("Hant", StringComparison.OrdinalIgnoreCase) || ui.Name.Contains("TW", StringComparison.OrdinalIgnoreCase) || ui.Name.Contains("HK", StringComparison.OrdinalIgnoreCase)
                ? "zh-Hant"
                : "zh-Hans";

        var twoLetter = SupportedCodes.FirstOrDefault(c => string.Equals(c, ui.TwoLetterISOLanguageName, StringComparison.OrdinalIgnoreCase));
        return twoLetter ?? "en";
    }

    private static Dictionary<string, string> LoadResourceDictionary(Assembly assembly, string code)
    {
        var resourceName = $"NotchPixel.Localization.strings.{code}.json";
        using var stream = assembly.GetManifestResourceStream(resourceName);
        if (stream is null) return new(StringComparer.Ordinal);

        try
        {
            var parsed = JsonSerializer.Deserialize<Dictionary<string, string>>(stream);
            return parsed ?? new(StringComparer.Ordinal);
        }
        catch
        {
            return new(StringComparer.Ordinal);
        }
    }
}
