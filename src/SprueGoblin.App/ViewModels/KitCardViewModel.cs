using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using SprueGoblin.App.Resources;
using SprueGoblin.Core.Catalog;

namespace SprueGoblin.App.ViewModels;

/// <summary>One kit in the library grid. The cover arrives later, loaded in the background.</summary>
public sealed partial class KitCardViewModel(KitSummary summary) : ObservableObject
{
    public KitSummary Summary { get; } = summary;

    public long Id => Summary.Id;

    public string Title => Summary.Title;

    /// <summary>"MakerSun · 43 parts", or just the parts when the creator is unknown.</summary>
    public string Details
    {
        get
        {
            if (Summary.Creator is { } creator)
            {
                return Texts.ForCount(Summary.PartCount, LibraryStrings.CardCreatorPart, LibraryStrings.CardCreatorParts, creator);
            }

            return Texts.ForCount(Summary.PartCount, LibraryStrings.CardPart, LibraryStrings.CardParts);
        }
    }

    [ObservableProperty]
    public partial Bitmap? Cover { get; set; }

    /// <summary>
    /// True when the cover is a picture that came with the kit, which fills the card; a render has a clear
    /// background and is shown whole.
    /// </summary>
    [ObservableProperty]
    public partial bool IsCoverPhoto { get; set; }
}
