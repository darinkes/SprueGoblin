using SprueGoblin.App.Resources;
using SprueGoblin.App.Services;
using SprueGoblin.App.ViewModels;
using SprueGoblin.Core.Catalog;
using SprueGoblin.Core.Enrichment;
using SprueGoblin.Core.Scanning;

namespace SprueGoblin.Tests;

public sealed class AnswerGuideViewModelTests : IDisposable
{
    private static readonly DateTimeOffset s_scannedAt = new(2026, 11, 1, 12, 0, 0, TimeSpan.Zero);

    private readonly TemporaryFolder _folder = new();
    private readonly CatalogDatabase _catalog;
    private readonly string _path;

    public AnswerGuideViewModelTests()
    {
        _catalog = new CatalogDatabase(_folder.Combine("catalog.db"));
        _path = _folder.Combine("answer-guide.txt");
        _catalog.SaveScan(_folder.Combine("library"), [Kit("goblin_warband", "Spear goblins"), Kit("goblin_warband", "Wolf riders"), Kit("clockwork", "Tin soldiers")], s_scannedAt);
    }

    public void Dispose()
    {
        _catalog.Dispose();
        _folder.Dispose();
    }

    [Fact]
    public void ANewUser_StartsWithNoFactions_AndTheUsualUnitTypes()
    {
        var page = new AnswerGuideViewModel(_path, _catalog);

        Assert.Equal("", page.FactionsText);
        Assert.Equal(string.Join('\n', AnswerGuide.DefaultUnitTypes), page.UnitTypesText);
        Assert.False(page.IsChanged);
    }

    [Fact]
    public void Suggestions_FromFolders_AreTickedIn_AndSaved()
    {
        var page = new AnswerGuideViewModel(_path, _catalog);
        Assert.Equal([("Goblin Warband", 2), ("Clockwork", 1)], page.Suggestions.Select(suggestion => (suggestion.Name, suggestion.KitCount)));
        Assert.Equal("Folder · 2 kits", page.Suggestions[0].SourceText);

        page.Suggestions[0].IsChosen = true;
        page.AddSuggestionsCommand.Execute(null);
        page.SaveCommand.Execute(null);

        Assert.Equal("Goblin Warband", page.FactionsText);
        Assert.Equal(["Clockwork"], page.Suggestions.Select(suggestion => suggestion.Name));
        Assert.Equal(["Goblin Warband"], AnswerGuideText.Load(_path).Factions);
        Assert.Equal(SettingsStrings.GuideSaved, page.StatusText);
        Assert.False(page.IsChanged);
    }

    [Fact]
    public void Saving_KeepsTheUsersComments_AndRevertGoesBack()
    {
        var page = new AnswerGuideViewModel(_path, _catalog)
        {
            FactionsText = "# Fantasy\nGoblin Warband | GOB",
            NotesText = "Goblins with wolves belong to the Goblin Warband.",
        };
        page.SaveCommand.Execute(null);

        page.FactionsText = "Something else";
        Assert.True(page.IsChanged);
        // "Saved" no longer holds once the user types again.
        Assert.Null(page.StatusText);
        page.RevertCommand.Execute(null);

        Assert.Equal("# Fantasy\nGoblin Warband | GOB", page.FactionsText);
        Assert.Contains("# Fantasy", File.ReadAllText(_path), StringComparison.Ordinal);
        Assert.Equal("Goblins with wolves belong to the Goblin Warband.", AnswerGuideText.Load(_path).Notes);
    }

    [Fact]
    public async Task Import_FillsTheEditors_AndExport_WritesThem()
    {
        string shared = _folder.Combine("shared.txt");
        File.WriteAllText(shared, "[Factions]\nClockwork Legion\n[Stands in for]\nSteam Walker = Vehicle\n");
        string exported = _folder.Combine("exported.txt");
        var page = new AnswerGuideViewModel(_path, _catalog, new FixedFiles(shared, exported));

        await page.ImportCommand.ExecuteAsync(null);

        Assert.Equal("Clockwork Legion", page.FactionsText);
        Assert.Equal("Steam Walker = Vehicle", page.UnitsText);
        Assert.True(page.IsChanged);

        await page.ExportCommand.ExecuteAsync(null);

        Assert.Equal(["Clockwork Legion"], AnswerGuideText.Parse(File.ReadAllText(exported)).Factions);
    }

    [Fact]
    public async Task ImportingAFactionList_KeepsTheUsersOwnLines()
    {
        string list = _folder.Combine("factions.txt");
        File.WriteAllText(list, "# A ready-made list.\n[Factions]\nClockwork Legion\nGoblin Warband\n");
        var page = new AnswerGuideViewModel(_path, _catalog, new FixedFiles(list, list))
        {
            FactionsText = "Goblin Warband | GOB",
            UnitsText = "Steam Walker = Vehicle",
            NotesText = "Bases are 32 mm.",
        };

        await page.ImportCommand.ExecuteAsync(null);

        Assert.Equal("Goblin Warband | GOB\nClockwork Legion", page.FactionsText);
        Assert.Equal("Steam Walker = Vehicle", page.UnitsText);
        Assert.Equal("Bases are 32 mm.", page.NotesText);
        Assert.Equal(Texts.ForCount(1, SettingsStrings.GuideImportedOne, SettingsStrings.GuideImported), page.StatusText);
    }

    [Fact]
    public void AFailedSave_IsAProblem_UntilTheNextEdit()
    {
        // A folder where the file's temporary copy should go makes writing fail.
        Directory.CreateDirectory(_path + ".tmp");
        var page = new AnswerGuideViewModel(_path, _catalog) { FactionsText = "Goblin Warband" };

        page.SaveCommand.Execute(null);

        Assert.True(page.IsStatusAProblem);
        Assert.True(page.IsChanged);
        page.FactionsText = "Clockwork Legion";
        Assert.False(page.IsStatusAProblem);
    }

    [Fact]
    public void LeavingTheSettings_SavesTheGuide_OrStaysToSayWhyNot()
    {
        int closed = 0;
        var page = new AnswerGuideViewModel(_path, _catalog) { FactionsText = "Goblin Warband" };
        var settings = new SettingsViewModel(new Core.AppSettings(), new NoPicker(), new NoPicker(), defaultSlicer: null, sessionFolder: null, _ => closed++) { AnswerGuide = page };

        settings.CloseCommand.Execute(null);

        Assert.Equal(1, closed);
        Assert.Equal(["Goblin Warband"], AnswerGuideText.Load(_path).Factions);

        Directory.CreateDirectory(_path + ".tmp");
        page.FactionsText = "Clockwork Legion";
        settings.CloseCommand.Execute(null);

        Assert.Equal(1, closed);
        Assert.True(settings.IsGuideShown);
        Assert.True(page.IsStatusAProblem);
    }

    private static Kit Kit(string collection, string title)
    {
        var file = new LibraryFile($"{collection}/{title}/body.stl", 1000, DateTime.UnixEpoch, FileKind.BinaryStl, 12, $"fp-{title}");
        return new Kit($"{collection}/{title}", collection, title, IsLooseFile: false, new SourceInfo(), null, [new KitFile(file)]);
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

    private sealed class FixedFiles(string open, string save) : ITextFilePicker
    {
        public Task<string?> PickTextFileAsync(string title)
        {
            return Task.FromResult<string?>(open);
        }

        public Task<string?> PickSaveTextFileAsync(string title, string suggestedName)
        {
            return Task.FromResult<string?>(save);
        }
    }
}
