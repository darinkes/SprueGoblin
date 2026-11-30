using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SprueGoblin.Core.Catalog;

namespace SprueGoblin.App.ViewModels;

/// <summary>The user's own tags in the library: their colours, and the Tags menu for the selected kits.</summary>
public sealed partial class LibraryViewModel
{
    // The colour of each of the user's tags, read with every refresh of the tags; small, a few dozen at most.
    private Dictionary<string, TagTone> _userTagTones = [];

    /// <summary>Every user tag, ticked when all selected kits have it, empty when none has, undecided for a mix.</summary>
    public ObservableCollection<TagOptionViewModel> SelectionTags { get; } = [];

    /// <summary>The name typed into the Tags menu's "New tag" box.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CreateTagCommand))]
    public partial string NewTagName { get; set; } = "";

    /// <summary>The colour the user chose for one of their tags; Outline when none.</summary>
    public TagTone UserTagTone(string tag)
    {
        return _userTagTones.GetValueOrDefault(tag, TagTone.Outline);
    }

    /// <summary>Creates a tag and puts it on the selected kits.</summary>
    [RelayCommand(CanExecute = nameof(CanCreateTag))]
    private void CreateTag()
    {
        string name = NewTagName.Trim();
        NewTagName = "";
        SetTagOnSelection(name, apply: true);
    }

    private bool CanCreateTag()
    {
        return HasSelection && NewTagName.Trim().Length > 0;
    }

    private void SetTagOnSelection(string tag, bool apply)
    {
        long[] kits = [.. SelectedKits.Select(card => card.Id)];
        if (apply)
        {
            _catalog.AddUserTag(kits, tag);
        }
        else
        {
            _catalog.RemoveUserTag(kits, tag);
        }

        UpdateCardsInPlace();
    }

    /// <summary>Fills the Tags menu for the selection; called when the selection or the tags change.</summary>
    private void UpdateSelectionTags()
    {
        CreateTagCommand.NotifyCanExecuteChanged();
        SelectionTags.Clear();
        if (SelectedKits.Count == 0)
        {
            return;
        }

        foreach (UserTag tag in _catalog.GetUserTags())
        {
            int having = SelectedKits.Count(card => card.Summary.UserTags?.Contains(tag.Name) == true);
            bool? isChecked = having == 0 ? false : having == SelectedKits.Count ? true : null;
            SelectionTags.Add(new TagOptionViewModel(tag.Name, UserTagTones.Parse(tag.Tone), isChecked, SetTagOnSelection));
        }
    }

    private void ReadUserTagTones()
    {
        _userTagTones = _catalog.GetUserTags().ToDictionary(tag => tag.Name, tag => UserTagTones.Parse(tag.Tone));
    }
}
