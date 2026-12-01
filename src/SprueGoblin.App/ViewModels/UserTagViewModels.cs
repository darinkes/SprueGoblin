using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SprueGoblin.App.Resources;
using SprueGoblin.App.Services;
using SprueGoblin.Core.Catalog;

namespace SprueGoblin.App.ViewModels;

/// <summary>The colours a user's tag can have; Outline, the default, is a tag without a fill.</summary>
public static class UserTagTones
{
    public static IReadOnlyList<TagTone> All { get; } =
        [TagTone.Outline, TagTone.Green, TagTone.Gold, TagTone.Blue, TagTone.Purple, TagTone.Lilac, TagTone.Grey];

    /// <summary>The tone stored for a tag, by name; Outline when none or an unknown one is stored.</summary>
    public static TagTone Parse(string? tone)
    {
        return Enum.TryParse(tone, out TagTone parsed) ? parsed : TagTone.Outline;
    }

    /// <summary>What the catalog keeps: the tone's name, or null for the default.</summary>
    public static string? ToStored(TagTone tone)
    {
        return tone == TagTone.Outline ? null : tone.ToString();
    }
}

/// <summary>
/// One of the user's tags in the settings: renamed in place, recoloured, deleted from every kit. Each change is
/// saved at once.
/// </summary>
public sealed partial class UserTagSettingViewModel : ObservableObject
{
    private readonly CatalogDatabase _catalog;
    private readonly IConfirmDialog? _confirm;
    private readonly Action _changed;
    private string _name;

    /// <param name="changed">Reads the list anew, e.g. after two tags became one or one was deleted.</param>
    public UserTagSettingViewModel(UserTag tag, CatalogDatabase catalog, IConfirmDialog? confirm, Action changed)
    {
        _catalog = catalog;
        _confirm = confirm;
        _changed = changed;
        _name = tag.Name;
        Count = tag.KitCount;
        Tone = UserTagTones.Parse(tag.Tone);
    }

    /// <summary>Renames the tag on every kit when set; an empty name keeps the old one.</summary>
    public string Name
    {
        get => _name;
        set
        {
            string name = value.Trim();
            if (name.Length > 0 && name != _name)
            {
                _catalog.RenameUserTag(_name, name);
                _name = name;
                _changed();
            }

            // Also after a refused name, so the box shows the name in use.
            OnPropertyChanged();
        }
    }

    public int Count { get; }

    /// <summary>"12 kits".</summary>
    public string CountText => Texts.ForCount(Count, LibraryStrings.KitCount, LibraryStrings.KitsCount);

    [ObservableProperty]
    public partial TagTone Tone { get; set; }

    public static IReadOnlyList<TagTone> AvailableTones => UserTagTones.All;

    partial void OnToneChanged(TagTone value)
    {
        _catalog.SetUserTagTone(_name, UserTagTones.ToStored(value));
    }

    /// <summary>Takes the tag off every kit, after asking; the files are never touched.</summary>
    [RelayCommand]
    private async Task DeleteAsync()
    {
        if (_confirm is not null)
        {
            string message = Texts.ForCount(Count, SettingsStrings.DeleteTagMessageOne, SettingsStrings.DeleteTagMessage);
            bool confirmed = await _confirm.ConfirmAsync(
                Texts.Format(SettingsStrings.DeleteTagTitle, _name), message, SettingsStrings.DeleteTagConfirm, isDestructive: true);
            if (!confirmed)
            {
                return;
            }
        }

        _catalog.DeleteUserTag(_name);
        _changed();
    }
}

/// <summary>
/// One of the user's tags in the library's Tags menu for the selection: ticked when every selected kit has it,
/// empty when none has, undecided (null) for a mix. Ticking or unticking applies it to the whole selection.
/// </summary>
public sealed class TagOptionViewModel(string name, TagTone tone, bool? isChecked, Action<string, bool> setTag) : ObservableObject
{
    private bool? _isChecked = isChecked;

    public string Name { get; } = name;

    public TagTone Tone { get; } = tone;

    public bool? IsChecked
    {
        get => _isChecked;
        set
        {
            if (_isChecked == value)
            {
                return;
            }

            // A three-state box goes from undecided to ticked: the user means "all of them".
            bool apply = value ?? true;
            _isChecked = apply;
            OnPropertyChanged();
            setTag(Name, apply);
        }
    }
}

/// <summary>A section of the settings page.</summary>
public sealed record SettingsSectionViewModel(SettingsSection Kind, string Name);

public enum SettingsSection
{
    General,
    Tags,
    Ai,
    Guide,
}
