using System.Globalization;
using System.Resources;

namespace FolderLeap.Core;

/// <summary>
/// Texts of the user interface, in English (Resources/Strings.resx) and Italian (Strings.it.resx).
/// They live in Core so that they can be checked by the tests on any platform.
/// </summary>
public static class UiText
{
    static readonly ResourceManager Resources = new("FolderLeap.Core.Resources.Strings", typeof(UiText).Assembly);
    static CultureInfo _culture = CultureInfo.CurrentUICulture;

    public static CultureInfo Culture => _culture;

    /// <summary>"auto" follows the display language of the system; "it" and "en" force a language.</summary>
    public static void SetLanguage(string? language)
    {
        _culture = language?.Trim().ToLowerInvariant() switch
        {
            "it" => CultureInfo.GetCultureInfo("it"),
            "en" => CultureInfo.GetCultureInfo("en"),
            _ => CultureInfo.CurrentUICulture,
        };
    }

    /// <summary>The text for a key; the key itself when it does not exist, so a typo is visible but harmless.</summary>
    public static string Get(string key) => Resources.GetString(key, _culture) ?? key;

    public static string Format(string key, params object?[] args) => string.Format(_culture, Get(key), args);

    /// <summary>All keys defined for a culture name ("" = English), for consistency checks.</summary>
    public static Dictionary<string, string> All(string cultureName)
    {
        var culture = cultureName.Length == 0 ? CultureInfo.InvariantCulture : CultureInfo.GetCultureInfo(cultureName);
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        // The set is cached by the resource manager: it must not be disposed here.
        var set = Resources.GetResourceSet(culture, createIfNotExists: true, tryParents: false);
        if (set is null) return result;
        foreach (System.Collections.DictionaryEntry entry in set)
            if (entry.Key is string key && entry.Value is string value) result[key] = value;
        return result;
    }
}
