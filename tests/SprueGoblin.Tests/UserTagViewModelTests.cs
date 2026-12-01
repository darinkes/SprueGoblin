using SprueGoblin.App.Services;
using SprueGoblin.App.ViewModels;
using SprueGoblin.Core;
using SprueGoblin.Core.Catalog;
using SprueGoblin.Core.Scanning;
using SprueGoblin.Meshes;

namespace SprueGoblin.Tests;

public sealed class UserTagViewModelTests : IDisposable
{
    private static readonly DateTimeOffset s_scannedAt = new(2026, 11, 1, 12, 0, 0, TimeSpan.Zero);

    private readonly TemporaryFolder _folder = new();
    private readonly CatalogDatabase _catalog;
    private readonly long[] _kits;

    public UserTagViewModelTests()
    {
        _catalog = new CatalogDatabase(_folder.Combine("catalog.db"));
        string[] titles = ["Brass Behemoth", "Cutthroats", "Pike goblins"];
        _catalog.SaveScan(_folder.Combine("library"), [.. titles.Select(title =>
        {
            var file = new LibraryFile($"cinder/{title}/body.stl", 1000, DateTime.UnixEpoch, FileKind.BinaryStl, 12, $"fp-{title}");
            return new Kit($"cinder/{title}", "cinder", title, IsLooseFile: false, new SourceInfo(), null, [new KitFile(file)]);
        })], s_scannedAt);
        IReadOnlyList<KitSummary> kits = _catalog.Search("");
        _kits = [.. titles.Select(title => kits.Single(kit => kit.Title == title).Id)];
    }

    public void Dispose()
    {
        _catalog.Dispose();
        _folder.Dispose();
    }

    [Fact]
    public void Settings_HaveSections_AndListTheUsersTags()
    {
        _catalog.AddUserTag([_kits[0], _kits[1]], "to paint");

        SettingsViewModel settings = Settings();

        Assert.Equal([SettingsSection.General, SettingsSection.Tags, SettingsSection.Ai, SettingsSection.Guide], settings.Sections.Select(section => section.Kind));
        Assert.True(settings.IsGeneralShown);
        settings.SelectedSection = settings.Sections[3];
        Assert.True(settings.IsGuideShown);
        Assert.False(settings.IsAiShown);
        settings.SelectedSection = settings.Sections[1];
        Assert.True(settings.IsTagsShown);
        UserTagSettingViewModel tag = Assert.Single(settings.TagSettings);
        Assert.Equal(("to paint", "2 kits", TagTone.Outline), (tag.Name, tag.CountText, tag.Tone));
    }

    [Fact]
    public void RenameAndColour_AreSavedAtOnce()
    {
        _catalog.AddUserTag([_kits[0]], "to paint");
        SettingsViewModel settings = Settings();

        settings.TagSettings[0].Name = "next up";
        settings.TagSettings[0].Tone = TagTone.Gold;

        Assert.Equal([new UserTag("next up", 1, "Gold")], _catalog.GetUserTags());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Delete_AsksFirst(bool confirmed)
    {
        _catalog.AddUserTag([_kits[0]], "to paint");
        var confirm = new FixedConfirm(confirmed);
        SettingsViewModel settings = Settings(confirm);

        await settings.TagSettings[0].DeleteCommand.ExecuteAsync(null);

        Assert.Equal("Delete the tag “to paint”?", confirm.Title);
        Assert.Equal(confirmed ? 0 : 1, _catalog.GetUserTags().Count);
        Assert.Equal(confirmed, !settings.HasTagSettings);
    }

    [Fact]
    public async Task SelectionTags_ShowAllNoneOrSome_AndApplyToTheSelection()
    {
        _catalog.AddUserTag([_kits[0], _kits[1]], "to paint");
        _catalog.AddUserTag([_kits[0]], "printed");
        LibraryViewModel library = await Library();
        library.SelectedKits.Add(library.Kits.Single(kit => kit.Title == "Brass Behemoth"));
        library.SelectedKits.Add(library.Kits.Single(kit => kit.Title == "Cutthroats"));

        Assert.Equal([("printed", (bool?)null), ("to paint", true)], library.SelectionTags.Select(tag => (tag.Name, tag.IsChecked)));

        library.SelectionTags.Single(tag => tag.Name == "printed").IsChecked = true;

        Assert.Equal(2, _catalog.GetUserTags().Single(tag => tag.Name == "printed").KitCount);
        Assert.Equal([true, true], library.SelectionTags.Select(tag => tag.IsChecked));
    }

    [Fact]
    public async Task CreateTag_PutsANewTagOnTheSelection()
    {
        LibraryViewModel library = await Library();
        library.SelectedKits.Add(library.Kits[0]);
        Assert.False(library.CreateTagCommand.CanExecute(null));

        library.NewTagName = " to paint ";
        library.CreateTagCommand.Execute(null);

        Assert.Equal("", library.NewTagName);
        Assert.Equal([new UserTag("to paint", 1, null)], _catalog.GetUserTags());
        Assert.Equal("to paint", Assert.Single(library.Kits[0].Tags).Name);
    }

    [Fact]
    public async Task AColouredTag_ShowsItsColourOnCardsAndInTheSidebar()
    {
        _catalog.AddUserTag([_kits[0]], "to paint");
        _catalog.SetUserTagTone("to paint", "Gold");

        LibraryViewModel library = await Library();

        Assert.Equal(TagTone.Gold, library.TagGroups.Single(group => group.Kind == TagKind.UserTag).Tags[0].Tone);
        Assert.Equal(TagTone.Gold, library.Kits.Single(kit => kit.Title == "Brass Behemoth").Tags[0].Tone);
    }

    [Fact]
    public async Task TheCover_ShowsTheUsersTagsOnly_TwoAndACount()
    {
        _catalog.AddUserTag([_kits[0]], "to paint");
        _catalog.AddUserTag([_kits[0]], "printed");
        _catalog.AddUserTag([_kits[0]], "tournament");
        _catalog.SetUserTagTone("printed", "Gold");
        _catalog.SaveEnrichment(_kits[0], "test", "model", new Core.Enrichment.KitEnrichment("Kiln", "Monster", "", "", ["wings"], IsNsfw: false, 0.5, []), s_scannedAt);

        LibraryViewModel library = await Library();
        KitCardViewModel card = library.Kits.Single(kit => kit.Title == "Brass Behemoth");

        Assert.Equal(["printed", "to paint"], card.CoverTags.Select(tag => tag.Name));
        Assert.Equal(TagTone.Gold, card.CoverTags[0].Tone);
        Assert.Equal("+1", card.MoreCoverTagsText);
        Assert.Equal("printed, to paint, tournament", card.CoverTagsToolTip);
        Assert.Null(library.Kits.Single(kit => kit.Title == "Cutthroats").MoreCoverTagsText);
        Assert.False(library.Kits.Single(kit => kit.Title == "Cutthroats").HasCoverTags);
    }

    private SettingsViewModel Settings(IConfirmDialog? confirm = null)
    {
        return new SettingsViewModel(new AppSettings(), new NoPicker(), new NoPicker(), defaultSlicer: null, sessionFolder: null, _ => { }, catalog: _catalog, confirm: confirm);
    }

    private Task<LibraryViewModel> Library()
    {
        var worker = new PreviewWorker(_catalog, new PreviewStore(_folder.Combine("thumbnails")));
        var library = new LibraryViewModel(_catalog, [], worker, new NoCovers());
        library.ShowKits();
        return Task.FromResult(library);
    }

    private sealed class FixedConfirm(bool answer) : IConfirmDialog
    {
        public string? Title { get; private set; }

        public Task<bool> ConfirmAsync(string title, string message, string confirmText, bool isDestructive = false)
        {
            Title = title;
            return Task.FromResult(answer);
        }
    }

    private sealed class NoPicker : IFolderPicker, IFilePicker
    {
        public Task<string?> PickFolderAsync(string title)
        {
            return Task.FromResult<string?>(null);
        }

        public Task<IReadOnlyList<string>> PickFoldersAsync(string title)
        {
            return Task.FromResult<IReadOnlyList<string>>([]);
        }

        public Task<string?> PickFileAsync(string title)
        {
            return Task.FromResult<string?>(null);
        }

        public Task<IReadOnlyList<string>> PickModelFilesAsync(string title)
        {
            return Task.FromResult<IReadOnlyList<string>>([]);
        }
    }

    private sealed class NoCovers : ICoverLoader
    {
        public void Load(IReadOnlyList<KitCardViewModel> cards)
        {
        }

        public void LoadOne(KitCardViewModel card)
        {
        }
    }
}
