using System.Globalization;

namespace SprueGoblin.App.Services;

/// <summary>
/// Picks the language of the user interface. Texts come from the Resources\*Strings.resx files and follow
/// <see cref="CultureInfo.CurrentUICulture"/>; dates and numbers keep following the user's region settings
/// (<see cref="CultureInfo.CurrentCulture"/>), as in other desktop apps.
/// </summary>
public static class UiLanguage
{
    /// <summary>English comes first: it is the fallback for every language SprueGoblin doesn't speak.</summary>
    public static IReadOnlyList<CultureInfo> Supported { get; } = [CultureInfo.GetCultureInfo("en"), CultureInfo.GetCultureInfo("de")];

    /// <summary>The system's display language, remembered before <see cref="Apply"/> replaces it.</summary>
    public static CultureInfo SystemLanguage { get; } = CultureInfo.CurrentUICulture;

    /// <summary>The language the user interface runs in since <see cref="Apply"/>.</summary>
    public static CultureInfo Current { get; private set; } = Supported[0];

    /// <param name="setting">The saved choice ("en", "de"), or null to follow <paramref name="systemLanguage"/>.</param>
    public static CultureInfo Resolve(string? setting, CultureInfo systemLanguage)
    {
        return Find(setting) ?? Find(systemLanguage.TwoLetterISOLanguageName) ?? Supported[0];
    }

    /// <summary>Switches the texts to <paramref name="language"/>; call it before the first view model or window exists.</summary>
    public static void Apply(CultureInfo language)
    {
        Current = language;
        CultureInfo.DefaultThreadCurrentUICulture = language;
        CultureInfo.CurrentUICulture = language;
    }

    private static CultureInfo? Find(string? code)
    {
        return Supported.FirstOrDefault(language => string.Equals(language.Name, code, StringComparison.OrdinalIgnoreCase));
    }
}
