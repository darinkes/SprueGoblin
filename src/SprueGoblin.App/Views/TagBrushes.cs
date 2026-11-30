using Avalonia;
using Avalonia.Data.Converters;
using Avalonia.Media;
using SprueGoblin.App.Resources;
using SprueGoblin.App.ViewModels;

namespace SprueGoblin.App.Views;

/// <summary>
/// Turns a tag's tone into brushes from Styles/Tokens.axaml: the pill's fill, a text colour that stays
/// readable on it, and an outline. The user's own tags are outlined in green instead of filled, so they
/// never look like something the AI or the scan added.
/// </summary>
public static class TagBrushes
{
    public static FuncValueConverter<TagTone, IBrush?> Fill { get; } = new(tone => tone == TagTone.Outline
        ? Brushes.Transparent
        : Find(FillKey(tone)));

    /// <summary>
    /// The fill of a pill on a card's cover: an outlined tag gets a dark backdrop there, since its light text would
    /// vanish on a bright picture.
    /// </summary>
    public static FuncValueConverter<TagTone, IBrush?> CoverFill { get; } = new(tone => tone == TagTone.Outline
        ? Find("CoverPillBackdropBrush")
        : Find(FillKey(tone)));

    public static FuncValueConverter<TagTone, IBrush?> Foreground { get; } = new(tone => tone == TagTone.Outline
        ? Find("TextBrush")
        : Find("WindowBackgroundBrush"));

    public static FuncValueConverter<TagTone, IBrush?> Outline { get; } = new(tone => tone == TagTone.Outline
        ? Find("GoblinGreenBrush")
        : Brushes.Transparent);

    /// <summary>The colour's name in the user's language, for the colour list of a tag.</summary>
    public static FuncValueConverter<TagTone, string> Name { get; } = new(tone => tone switch
    {
        TagTone.Green => ExplorerStrings.ToneGreen,
        TagTone.Gold => ExplorerStrings.ToneGold,
        TagTone.Blue => ExplorerStrings.ToneBlue,
        TagTone.Purple => ExplorerStrings.TonePurple,
        TagTone.Lilac => ExplorerStrings.ToneLilac,
        TagTone.Grey => ExplorerStrings.ToneGrey,
        _ => ExplorerStrings.ToneOutline,
    });

    private static string FillKey(TagTone tone)
    {
        return tone switch
        {
            TagTone.Purple => "TagPurpleBrush",
            TagTone.Gold => "TagGoldBrush",
            TagTone.Blue => "TagBlueBrush",
            TagTone.Lilac => "TagLilacBrush",
            TagTone.Grey => "TagGreyBrush",
            _ => "GoblinGreenBrush",
        };
    }

    private static IBrush? Find(string key)
    {
        object? brush = null;
        Application.Current?.TryGetResource(key, theme: null, out brush);
        return brush as IBrush;
    }
}
