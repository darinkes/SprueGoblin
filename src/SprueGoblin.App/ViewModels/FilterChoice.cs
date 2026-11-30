namespace SprueGoblin.App.ViewModels;

/// <summary>One entry of a filter's drop-down. Compared by value, so a rebuilt list keeps the selection.</summary>
/// <param name="Value">What the filter is set to; null for "all".</param>
public sealed record FilterChoice(string Label, object? Value);
