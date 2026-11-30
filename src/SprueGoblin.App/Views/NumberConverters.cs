using Avalonia.Data.Converters;

namespace SprueGoblin.App.Views;

/// <summary>Comparisons of numbers for bindings, which compiled bindings cannot express inline.</summary>
public static class NumberConverters
{
    /// <summary>True for zero, e.g. for a progress bar that has nothing finished to show yet.</summary>
    public static readonly IValueConverter IsZero = new FuncValueConverter<int, bool>(value => value == 0);
}
