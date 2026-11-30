using System.Globalization;

namespace SprueGoblin.App.Resources;

/// <summary>Fills in texts from the *Strings classes.</summary>
public static class Texts
{
    /// <summary>Puts <paramref name="values"/> into the placeholders, formatted for the user's region (dates, numbers).</summary>
    public static string Format(string text, params object?[] values)
    {
        return string.Format(CultureInfo.CurrentCulture, text, values);
    }

    /// <summary>
    /// Picks the singular or plural text for <paramref name="count"/> and fills it in. Both texts take the same
    /// values, the count first: "{0} model folder: {1}" and "{0} model folders: {1}".
    /// </summary>
    public static string ForCount(int count, string one, string many, params object?[] moreValues)
    {
        return Format(count == 1 ? one : many, [count, .. moreValues]);
    }
}
