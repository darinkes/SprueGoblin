using System.Globalization;
using Avalonia.Data.Converters;

namespace SprueGoblin.App.Views;

/// <summary>Text changes for bindings that are a matter of looks, not of what the text says.</summary>
public static class TextConverters
{
    /// <summary>Capitals for section labels; Avalonia has no text transform of its own.</summary>
    public static readonly IValueConverter ToUpper =
        new FuncValueConverter<string?, string?>(value => value?.ToUpper(CultureInfo.CurrentCulture));
}
