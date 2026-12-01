using System.Globalization;
using System.Text.Json;

namespace Tellio.Core.Infrastructure;

public static class L10n
{
    public static readonly string[] SupportedLanguages = ["en", "es", "de", "fr", "pt-PT", "pl"];

    private static Dictionary<string, string> _strings = new(StringComparer.Ordinal);
    private static string _activeCode = "en";

    public static string ActiveLanguageCode => _activeCode;

    public static CultureInfo DisplayCulture
    {
        get
        {
            try
            {
                return CultureInfo.GetCultureInfo(_activeCode);
            }
            catch
            {
                return CultureInfo.GetCultureInfo("en");
            }
        }
    }

    public static string CatalogueLanguageForApp => _activeCode switch
    {
        "es" => "es-ES",
        "de" => "de-DE",
        "fr" => "fr-FR",
        "pt-PT" => "pt-PT",
        "pl" => "pl-PL",
        _ => "en-GB",
    };

    public static void LoadCatalog(string? chosenLanguage, Func<string, Stream?> openLocaleStream)
    {
        string resolved = ResolveLanguage(chosenLanguage);
        _activeCode = resolved;
        _strings = ReadCatalog(openLocaleStream(resolved))
            ?? ReadCatalog(openLocaleStream("en"))
            ?? new Dictionary<string, string>(StringComparer.Ordinal);
    }

    public static void LoadCatalogFromDictionary(string languageCode, Dictionary<string, string> map)
    {
        _activeCode = SupportedLanguages.Contains(languageCode) ? languageCode : "en";
        _strings = new Dictionary<string, string>(map, StringComparer.Ordinal);
    }

    public static string ResolveLanguage(string? chosen)
    {
        if (!string.IsNullOrWhiteSpace(chosen) && SupportedLanguages.Contains(chosen))
            return chosen;

        var ui = CultureInfo.CurrentUICulture;
        if (SupportedLanguages.Contains(ui.Name)) return ui.Name;
        if (ui.TwoLetterISOLanguageName == "pt") return "pt-PT";
        if (SupportedLanguages.Contains(ui.TwoLetterISOLanguageName)) return ui.TwoLetterISOLanguageName;
        return "en";
    }

    public static string T(string key) =>
        _strings.TryGetValue(key, out var val) ? val : key;

    public static string Format(string key, params object?[] args)
    {
        var template = T(key);
        try
        {
            return string.Format(DisplayCulture, template, args);
        }
        catch
        {
            return template;
        }
    }

    public static string LanguageName(string identifier)
    {
        try
        {
            var target = CultureInfo.GetCultureInfo(identifier);
            // .NET DisplayName / NativeName respects system culture; resolve using DisplayCulture when possible
            var name = _activeCode == "en" ? target.EnglishName : target.NativeName;
            if (string.IsNullOrEmpty(name)) return identifier;
            return char.ToUpper(name[0], DisplayCulture) + name[1..];
        }
        catch
        {
            return identifier;
        }
    }

    public static string RegionName(string regionCode)
    {
        try
        {
            var region = new RegionInfo(regionCode);
            return _activeCode == "en" ? region.EnglishName : region.NativeName;
        }
        catch
        {
            return regionCode;
        }
    }

    private static Dictionary<string, string>? ReadCatalog(Stream? stream)
    {
        if (stream is null) return null;
        using (stream)
        {
            return JsonSerializer.Deserialize<Dictionary<string, string>>(stream);
        }
    }
}
