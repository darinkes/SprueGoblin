using System.Globalization;
using SprueGoblin.App.Resources;
using SprueGoblin.App.Services;
using SprueGoblin.App.ViewModels;
using SprueGoblin.Core.Catalog;
using SprueGoblin.Core.Diagnostics;
using SprueGoblin.Core.Enrichment;
using SprueGoblin.Core.Scanning;
using SprueGoblin.Meshes;
using SprueGoblin.Tests.Enrichment;
using SprueGoblin.Tests.Meshes;
using SprueGoblin.Tests.Scanning;

namespace SprueGoblin.Tests;

public sealed class LibraryViewModelTests : IDisposable
{
    private readonly TemporaryFolder _data = new();
    private readonly TestLibrary _library = new();
    private readonly CatalogDatabase _catalog;
    private readonly PreviewStore _store;
    private readonly RecordingCoverLoader _covers = new();

    public LibraryViewModelTests()
    {
        _catalog = new CatalogDatabase(_data.Combine("catalog.db"));
        _store = new PreviewStore(_data.Combine("thumbnails"));
        byte[] cube = MeshFiles.BinaryStl([.. Shapes.Cube(10).Triangles()]);
        _library
            .Text("dusk_guard/Pike goblins/README.txt", "Pike goblins by MakerMoss on Thingiverse: https://www.thingiverse.com/thing:1")
            .Add("dusk_guard/Pike goblins/files/body.stl", cube)
            .Add("dusk_guard/Pike goblins/files/head.stl", MeshFiles.BinaryStl([.. Shapes.Pyramid(10).Triangles()]))
            .Add("devils/Brass Behemoth/Unsupported/BB1_Body.stl", cube)
            .Add("devils/Mutant.stl", MeshFiles.BinaryStl([.. Shapes.Pyramid(5).Triangles()]));
    }

    public void Dispose()
    {
        _catalog.Dispose();
        _library.Dispose();
        _data.Dispose();
    }

    [Fact]
    public async Task Refresh_ScansAndShowsTheKits()
    {
        LibraryViewModel viewModel = Create();

        await viewModel.RefreshCommand.ExecuteAsync(null);

        Assert.Equal(["Brass Behemoth", "Mutant", "Pike goblins"], viewModel.Kits.Select(kit => kit.Title));
        Assert.Null(viewModel.EmptyText);
    }

    [Fact]
    public async Task Refresh_RendersThePreviews()
    {
        LibraryViewModel viewModel = Create();

        await viewModel.RefreshCommand.ExecuteAsync(null);

        foreach (KitCardViewModel card in viewModel.Kits)
        {
            Assert.True(_store.Has(card.Summary.CoverFingerprint!), card.Title);
        }

        Assert.NotEmpty(_covers.Single);
    }

    [Fact]
    public async Task Refresh_OfAMissingFolder_SaysSoAndKeepsGoing()
    {
        LibraryViewModel viewModel = Create(_data.Combine("unplugged drive"));

        await viewModel.RefreshCommand.ExecuteAsync(null);

        Assert.Contains(viewModel.Activity.Results, result => result.Kind == ActivityResultKind.Warning && result.Text.Contains("can't be read", StringComparison.Ordinal));
        Assert.True(viewModel.Activity.HasWarnings);
        Assert.Equal(LibraryStringsNoKits, viewModel.EmptyText);
    }

    [Fact]
    public async Task Refresh_LogsWhatTheScanFound()
    {
        var log = new RecordingLog();
        LibraryViewModel viewModel = Create(log: log);

        await viewModel.RefreshCommand.ExecuteAsync(null);

        RecordingLog.Entry entry = Assert.Single(log.Entries);
        Assert.Equal((LogLevel.Info, "Scan"), (entry.Level, entry.Area));
        Assert.StartsWith($"{_library.Root}: 3 kits, ", entry.Message, StringComparison.Ordinal);
        Assert.Matches(@"0 unreadable files, 0 unreadable folders, in \d+\.\d s$", entry.Message);
    }

    [Fact]
    public async Task Refresh_OfAMissingFolder_LogsAWarning()
    {
        var log = new RecordingLog();
        string unplugged = _data.Combine("unplugged drive");
        LibraryViewModel viewModel = Create(unplugged, log: log);

        await viewModel.RefreshCommand.ExecuteAsync(null);

        Assert.Contains(log.Entries, entry => entry is { Level: LogLevel.Warning, Area: "Scan" } && entry.Message == $"{unplugged}: not found");
    }

    [Fact]
    public async Task CancelledRefresh_EndsQuietly()
    {
        // The command rethrows exceptions on the UI thread, where they end the app: closing the window during
        // a scan must not do that.
        LibraryViewModel viewModel = Create();

        viewModel.RefreshCommand.Execute(null);
        viewModel.RefreshCancelCommand.Execute(null);
        await viewModel.RefreshCommand.ExecutionTask!;

        Assert.False(viewModel.RefreshCommand.IsRunning);
    }

    [Fact]
    public async Task ATurnedPart_ReloadsTheCoversThatShowIt()
    {
        // A card keeps the cover it loaded; after a part was turned and drawn again, that cover is the old picture.
        LibraryViewModel viewModel = Create();
        await viewModel.RefreshCommand.ExecuteAsync(null);
        KitCardViewModel card = viewModel.Kits.Single(kit => kit.Title == "Pike goblins");
        lock (_covers.Single)
        {
            _covers.Single.Clear();
        }

        viewModel.ReloadCoversOf(card.Summary.CoverFingerprint!);

        // The body of the Brass Behemoth is the same cube, so its cover shows the same mesh and comes again too.
        Assert.Equal(
            ["Brass Behemoth", "Pike goblins"],
            _covers.Single.Select(reloaded => reloaded.Title).Order(StringComparer.Ordinal));
        Assert.All(_covers.Single, reloaded => Assert.Equal(card.Summary.CoverFingerprint, reloaded.Summary.CoverFingerprint));
        Assert.Null(card.Cover);
    }

    [Fact]
    public async Task Search_FiltersTheKits()
    {
        LibraryViewModel viewModel = Create();
        await viewModel.RefreshCommand.ExecuteAsync(null);

        viewModel.SearchText = "makermoss";

        KitCardViewModel kit = Assert.Single(viewModel.Kits);
        Assert.Equal("Pike goblins", kit.Title);
        Assert.Equal("1 kit matches", viewModel.Status);
    }

    [Fact]
    public async Task Collections_AreTheSidebarsFolders()
    {
        LibraryViewModel viewModel = Create();
        await viewModel.RefreshCommand.ExecuteAsync(null);

        Assert.Equal(["All kits", "devils", "dusk_guard"], viewModel.Collections.Select(collection => collection.Label));
        Assert.Equal([3, 2, 1], viewModel.Collections.Select(collection => collection.Count));
        Assert.True(viewModel.SelectedCollection?.IsAll);
        Assert.Equal("All kits", viewModel.PageTitle);

        viewModel.SelectedCollection = viewModel.Collections[1];

        Assert.Equal(["Brass Behemoth", "Mutant"], viewModel.Kits.Select(kit => kit.Title));
        Assert.Equal("devils", viewModel.PageTitle);
    }

    [Fact]
    public async Task TheChosenCollection_StaysChosen_WhenTheLibraryIsScannedAgain()
    {
        LibraryViewModel viewModel = Create();
        await viewModel.RefreshCommand.ExecuteAsync(null);
        viewModel.SelectedCollection = viewModel.Collections.Single(collection => collection.Name == "dusk_guard");

        await viewModel.RefreshCommand.ExecuteAsync(null);

        Assert.Equal("dusk_guard", viewModel.SelectedCollection?.Name);
        Assert.Equal(["Pike goblins"], viewModel.Kits.Select(kit => kit.Title));
    }

    [Fact]
    public async Task Tags_ShowWhatTheViewHas_AndFilter()
    {
        LibraryViewModel viewModel = Create();
        await viewModel.RefreshCommand.ExecuteAsync(null);
        TagGroupViewModel status = viewModel.TagGroups[0];
        Assert.Equal(TagKind.Status, status.Kind);
        Assert.Equal(("Not described", 3), (status.Tags[0].Name, status.Tags[0].Count));
        Assert.Equal("3 kits · 3 not described", viewModel.PageSubtitle);

        TagViewModel head = viewModel.TagGroups.Single(group => group.Kind == TagKind.Part).Tags.Single(tag => tag.Name == "Head");
        head.ToggleCommand.Execute(null);

        Assert.Equal(["Pike goblins"], viewModel.Kits.Select(kit => kit.Title));
        TagViewModel chip = Assert.Single(viewModel.ActiveTags);
        Assert.True(chip.IsActive);
        Assert.Equal("Head", chip.Name);

        viewModel.ClearTagsCommand.Execute(null);
        Assert.Equal(3, viewModel.Kits.Count);
        Assert.Empty(viewModel.ActiveTags);
    }

    [Fact]
    public async Task Tags_GetTheirTone()
    {
        LibraryViewModel viewModel = Create();
        await viewModel.RefreshCommand.ExecuteAsync(null);

        Assert.Equal(TagTone.Grey, viewModel.TagGroups[0].Tags[0].Tone);
        Assert.Equal(TagTone.Green, new TagViewModel(new KitTag(TagKind.Status, KitTags.Described), 1, isActive: false).Tone);
        Assert.Equal(TagTone.Gold, new TagViewModel(new KitTag(TagKind.Faction, "Dusk Guard"), 1, isActive: false).Tone);
        Assert.Equal(TagTone.Outline, new TagViewModel(new KitTag(TagKind.UserTag, "to paint"), 1, isActive: false).Tone);
    }

    [Fact]
    public async Task DescribeSelection_QueuesTheChosenKits_AndMarksTheirCards()
    {
        LibraryViewModel viewModel = Create();
        await viewModel.RefreshCommand.ExecuteAsync(null);
        Assert.False(viewModel.DescribeSelectionCommand.CanExecute(null));

        viewModel.SelectedKits.Add(viewModel.Kits[0]);
        viewModel.SelectedKits.Add(viewModel.Kits[1]);
        Assert.Equal("2 kits selected", viewModel.SelectionText);
        Assert.False(viewModel.RemoveSelectionFromQueueCommand.CanExecute(null));
        viewModel.DescribeSelectionCommand.Execute(null);

        // Without an AI server the kits wait in the queue.
        Assert.Equal(2, viewModel.Queue.Count);
        Assert.True(viewModel.Kits[0].IsQueued);
        Assert.Equal("Waiting", viewModel.Kits[0].AiStateText);
        Assert.False(viewModel.Kits[2].IsQueued);
        Assert.True(viewModel.RemoveSelectionFromQueueCommand.CanExecute(null));

        viewModel.RemoveSelectionFromQueueCommand.Execute(null);
        Assert.Equal(0, viewModel.Queue.Count);
        Assert.False(viewModel.Kits[0].IsQueued);
    }

    [Fact]
    public async Task ADescribedKit_ShowsItsFactionAndTheAiBadge()
    {
        LibraryViewModel viewModel = Create(enricher: new FakeEnricher());
        await viewModel.RefreshCommand.ExecuteAsync(null);
        viewModel.SelectedKits.Add(viewModel.Kits.Single(kit => kit.Title == "Mutant"));

        viewModel.DescribeSelectionCommand.Execute(null);
        await viewModel.Queue.WhenIdle();

        KitCardViewModel mutant = viewModel.Kits.Single(kit => kit.Title == "Mutant");
        Assert.True(mutant.IsDescribed);
        Assert.False(mutant.IsQueued);
        Assert.Equal("Faction of Mutant", mutant.Faction);
        Assert.Equal("Faction of Mutant · 1 part", mutant.Subtitle);
    }

    [Fact]
    public async Task OpenSelection_AndShowInFolder_TakeOneKit()
    {
        var system = new RecordingSystem();
        LibraryViewModel viewModel = Create(system: system);
        await viewModel.RefreshCommand.ExecuteAsync(null);
        viewModel.SelectedKits.Add(viewModel.Kits[0]);
        viewModel.SelectedKits.Add(viewModel.Kits[1]);
        Assert.False(viewModel.OpenSelectionCommand.CanExecute(null));
        Assert.False(viewModel.ShowSelectionInFolderCommand.CanExecute(null));

        viewModel.ClearSelectionCommand.Execute(null);
        viewModel.SelectedKits.Add(viewModel.Kits.Single(kit => kit.Title == "Brass Behemoth"));
        viewModel.ShowSelectionInFolderCommand.Execute(null);

        Assert.Equal(Path.Combine(_library.Root, "devils", "Brass Behemoth"), system.Revealed);
    }

    [Fact]
    public async Task SortByColumn_TurnsRoundOnTheSecondClick()
    {
        LibraryViewModel viewModel = Create();
        await viewModel.RefreshCommand.ExecuteAsync(null);

        viewModel.SortByColumnCommand.Execute(KitColumn.Title);
        Assert.Equal(["Brass Behemoth", "Mutant", "Pike goblins"], viewModel.Kits.Select(kit => kit.Title));
        Assert.Equal("▲", viewModel.TitleSortGlyph);
        Assert.Equal("", viewModel.PartsSortGlyph);

        viewModel.SortByColumnCommand.Execute(KitColumn.Title);
        Assert.Equal(["Pike goblins", "Mutant", "Brass Behemoth"], viewModel.Kits.Select(kit => kit.Title));
        Assert.Equal("▼", viewModel.TitleSortGlyph);

        viewModel.SortByColumnCommand.Execute(KitColumn.Parts);
        Assert.Equal("Pike goblins", viewModel.Kits[0].Title);
        Assert.Equal("▼", viewModel.PartsSortGlyph);
        Assert.Equal(KitSort.MostParts, viewModel.SelectedSort?.Value);
    }

    [Fact]
    public void CardWidthAndLayout_AreKeptInTheSettings()
    {
        var settings = new Core.AppSettings { CardWidth = 300, LibraryShowsDetails = true };
        LibraryViewModel viewModel = Create(settings: settings);
        Assert.Equal(300, viewModel.CardWidth);
        Assert.True(viewModel.IsDetailsLayout);

        viewModel.CardWidth = 1000;
        viewModel.ShowCardsCommand.Execute(null);

        Assert.Equal(LibraryViewModel.MaxCardWidth, viewModel.CardWidth);
        Assert.Equal(LibraryViewModel.MaxCardWidth, settings.CardWidth);
        Assert.False(settings.LibraryShowsDetails);
    }

    [Fact]
    public void SidebarWidth_IsKeptInTheSettings_AndStaysWithinItsLimits()
    {
        var settings = new Core.AppSettings { SidebarWidth = 320 };
        LibraryViewModel viewModel = Create(settings: settings);
        Assert.Equal(320, viewModel.SidebarWidth);

        viewModel.SidebarWidth = 1000;
        Assert.Equal(LibraryViewModel.MaxSidebarWidth, viewModel.SidebarWidth);
        Assert.Equal(LibraryViewModel.MaxSidebarWidth, settings.SidebarWidth);

        viewModel.SidebarWidth = 20;
        Assert.Equal(LibraryViewModel.MinSidebarWidth, viewModel.SidebarWidth);

        viewModel.ResetSidebarWidth();
        Assert.Equal(LibraryViewModel.DefaultSidebarWidth, viewModel.SidebarWidth);
        Assert.Null(settings.SidebarWidth);
    }

    [Theory]
    [InlineData("en", "Infantry", "Infantry")]
    [InlineData("de", "Infantry", "Infanterie")]
    [InlineData("de", "vehicle", "Fahrzeug")]
    [InlineData("de", "Squad", "Squad")]
    public void UnitTypes_ShowInTheUsersLanguage(string language, string unitType, string expected)
    {
        // The AI answers with English unit types, so the filters work whatever the language.
        CultureInfo before = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);

            Assert.Equal(expected, TagViewModel.UnitTypeName(unitType));
        }
        finally
        {
            CultureInfo.CurrentUICulture = before;
        }
    }

    [Theory]
    [InlineData("de-DE", "German")]
    [InlineData("en-GB", "English")]
    public void TheAiAnswers_InTheInterfacesLanguage(string culture, string expected)
    {
        Assert.Equal(expected, AppServices.AnswerLanguage(CultureInfo.GetCultureInfo(culture)));
    }

    [Fact]
    public async Task AnEmptyLibrary_TakesDroppedFoldersAndFiles()
    {
        List<IReadOnlyList<string>> saved = [];
        using var downloads = new TestLibrary();
        downloads
            .Mesh("Lord of Storms/SD1_Body.stl")
            .Mesh("mutant.stl")
            .Png("cover.png");
        LibraryViewModel viewModel = Create(sources: [], saveSources: saved.Add);
        Assert.True(viewModel.IsLibraryEmpty);

        await viewModel.AddSourcesAsync([downloads.FullPath("Lord of Storms"), downloads.FullPath("mutant.stl"), downloads.FullPath("cover.png")]);

        Assert.False(viewModel.IsLibraryEmpty);
        Assert.Equal([downloads.FullPath("Lord of Storms"), downloads.FullPath("mutant.stl")], Assert.Single(saved));
        Assert.Equal(["Lord of Storms", "mutant"], viewModel.Kits.Select(kit => kit.Title));
        Assert.Equal("2 folders and files added", viewModel.Activity.Title);
        Assert.Equal(
            [("+2 kits · 2 parts", ActivityResultKind.Added), ("1 item skipped: not a folder or model file.", ActivityResultKind.Warning), ("1 preview rendered", ActivityResultKind.Info)],
            viewModel.Activity.Results.Select(result => (result.Text, result.Kind)));
        Assert.False(viewModel.Activity.CanShowAdded, "Everything is new in an empty library.");
        CollectionViewModel single = viewModel.Collections.Single(collection => !collection.IsAll);
        Assert.True(single.IsSingleKits);
        Assert.Equal("Single kits", single.Label);
    }

    [Fact]
    public async Task AFolderAlreadyInTheLibrary_IsNotAddedAgain()
    {
        LibraryViewModel viewModel = Create();
        await viewModel.RefreshCommand.ExecuteAsync(null);

        await viewModel.AddSourcesAsync([_library.FullPath("devils/Brass Behemoth")]);

        Assert.Equal([_library.Root], viewModel.Sources);
        Assert.Equal(("Nothing added", ActivityResultKind.Info), (viewModel.Activity.Title, Assert.Single(viewModel.Activity.Results).Kind));
        Assert.Equal("Already in the library.", viewModel.Activity.Results[0].Text);
    }

    [Fact]
    public async Task AddingToALibrary_ShowsWhatCameIn_AndCanShowItAlone()
    {
        using var downloads = new TestLibrary();
        downloads.Mesh("Lord of Storms/SD1_Body.stl").Mesh("Lord of Storms/SD1_Wing.stl");
        LibraryViewModel viewModel = Create(sources: [_library.FullPath("devils")]);
        await viewModel.RefreshCommand.ExecuteAsync(null);

        await viewModel.AddSourcesAsync([downloads.FullPath("Lord of Storms")]);

        ActivityViewModel activity = viewModel.Activity;
        Assert.True(activity.IsDone);
        Assert.Equal((ActivityKind.Add, "“Lord of Storms” added"), (activity.Kind, activity.Title));
        Assert.Equal("+1 kit · 2 parts", activity.Results[0].Text);
        Assert.True(activity.CanShowAdded);

        activity.ShowAddedCommand.Execute(null);

        Assert.True(viewModel.IsShowingAdded);
        Assert.Equal(["Lord of Storms"], viewModel.Kits.Select(kit => kit.Title));
        viewModel.ClearAddedFilterCommand.Execute(null);
        Assert.Equal(3, viewModel.Kits.Count);
    }

    [Fact]
    public async Task ARefreshThatChangedNothing_LeavesNoCard()
    {
        LibraryViewModel viewModel = Create();
        await viewModel.RefreshCommand.ExecuteAsync(null);
        Assert.True(viewModel.Activity.IsDone);
        Assert.Equal((ActivityKind.Update, "Library updated"), (viewModel.Activity.Kind, viewModel.Activity.Title));

        await viewModel.RefreshCommand.ExecuteAsync(null);

        Assert.False(viewModel.Activity.IsVisible);
        Assert.Equal("The library is up to date.", viewModel.Status);
    }

    [Fact]
    public async Task RemovingASource_SaysWhatWentAndWhatStays()
    {
        string[] both = [_library.FullPath("devils"), _library.FullPath("dusk_guard")];
        LibraryViewModel before = Create(sources: both);
        await before.RefreshCommand.ExecuteAsync(null);
        IReadOnlySet<long> kitsBefore = before.KitIds();
        foreach (string root in LibrarySources.RootsNotNeeded(_catalog.GetRoots(), [both[0]]))
        {
            _catalog.ForgetRoot(root);
        }

        LibraryViewModel after = Create(sources: [both[0]]);
        after.ExpectSourceChange(both, kitsBefore);
        await after.RefreshCommand.ExecuteAsync(null);

        Assert.Equal((ActivityKind.Remove, "“dusk_guard” removed"), (after.Activity.Kind, after.Activity.Title));
        Assert.Equal(
            [("−1 kit", ActivityResultKind.Removed), (ActivityStrings.RemovedKeeps, ActivityResultKind.Info)],
            after.Activity.Results.Select(result => (result.Text, result.Kind)));
    }

    [Fact]
    public void Activity_TellsTheTimeLeft_OnceItCanJudge()
    {
        var time = new SteppedTime();
        var activity = new ActivityViewModel(() => { }, () => { }, time);
        activity.Begin(ActivityKind.Update, "Updating");

        activity.ShowRendering(new PreviewProgress(0, 100));
        time.Advance(TimeSpan.FromSeconds(2));
        activity.ShowRendering(new PreviewProgress(2, 100));
        Assert.Null(activity.RemainingText);

        time.Advance(TimeSpan.FromSeconds(28));
        activity.ShowRendering(new PreviewProgress(10, 100));

        Assert.Equal("About 5 min left", activity.RemainingText);
        Assert.Equal(0.1, activity.Progress, 3);
        Assert.Equal("Step 2 of 2 · Rendering previews", activity.StepText);
        Assert.Equal("10 of 100 previews", activity.Detail);
    }

    [Fact]
    public void Activity_JudgesTheTimeLeftByTheWork_NotTheCount()
    {
        // The biggest meshes come first: ten of a hundred previews can be half the work.
        var time = new SteppedTime();
        var activity = new ActivityViewModel(() => { }, () => { }, time);
        activity.Begin(ActivityKind.Update, "Updating");
        activity.ShowRendering(new PreviewProgress(0, 100, WorkDone: 0, WorkTotal: 1000));

        time.Advance(TimeSpan.FromMinutes(2));
        activity.ShowRendering(new PreviewProgress(10, 100, WorkDone: 500, WorkTotal: 1000));

        Assert.Equal(0.5, activity.Progress, 3);
        Assert.Equal("10 of 100 previews", activity.Detail);
        Assert.Equal("About 2 min left", activity.RemainingText);
    }

    [Fact]
    public void CanAdd_TakesFoldersAndModelFilesOnly()
    {
        Assert.True(LibraryViewModel.CanAdd([_library.FullPath("devils"), _library.FullPath("missing.png")]));
        Assert.False(LibraryViewModel.CanAdd([_library.FullPath("dusk_guard/Pike goblins/README.txt")]));
    }

    [Fact]
    public async Task ShowQueue_SwitchesTheContent_UntilAFolderIsChosen()
    {
        LibraryViewModel viewModel = Create();
        await viewModel.RefreshCommand.ExecuteAsync(null);

        viewModel.ShowQueueCommand.Execute(null);

        Assert.True(viewModel.IsQueueShown);
        Assert.Null(viewModel.SelectedCollection);
        Assert.Equal("AI queue", viewModel.PageTitle);

        viewModel.SelectedCollection = viewModel.Collections[0];
        Assert.False(viewModel.IsQueueShown);
    }

    [Fact]
    public async Task ActiveTags_StayActive_WhenTheLibraryIsScannedAgain()
    {
        LibraryViewModel viewModel = Create();
        await viewModel.RefreshCommand.ExecuteAsync(null);
        viewModel.TagGroups.Single(group => group.Kind == TagKind.Creator).Tags.Single(tag => tag.Name == "MakerMoss").ToggleCommand.Execute(null);

        await viewModel.RefreshCommand.ExecuteAsync(null);

        Assert.Equal("MakerMoss", Assert.Single(viewModel.ActiveTags).Name);
        Assert.Equal(["Pike goblins"], viewModel.Kits.Select(kit => kit.Title));
    }

    [Fact]
    public async Task TagsWithoutMatches_SaySo()
    {
        LibraryViewModel viewModel = Create();
        await viewModel.RefreshCommand.ExecuteAsync(null);
        viewModel.TagGroups.Single(group => group.Kind == TagKind.Part).Tags.Single(tag => tag.Name == "Head").ToggleCommand.Execute(null);

        viewModel.SelectedCollection = viewModel.Collections.Single(collection => collection.Name == "devils");

        Assert.Empty(viewModel.Kits);
        Assert.Equal("No kit matches these filters.", viewModel.EmptyText);
    }

    [Fact]
    public async Task Sort_ByMostParts_PutsTheBiggestKitFirst()
    {
        LibraryViewModel viewModel = Create();
        await viewModel.RefreshCommand.ExecuteAsync(null);

        viewModel.SelectedSort = viewModel.SortChoices.Single(choice => choice.Label == "Most parts");

        Assert.Equal("Pike goblins", viewModel.Kits[0].Title);
        Assert.Equal("3 kits", viewModel.Status);
    }

    [Fact]
    public async Task Search_WithoutMatches_SaysSo()
    {
        LibraryViewModel viewModel = Create();
        await viewModel.RefreshCommand.ExecuteAsync(null);

        viewModel.SearchText = "  tyranid ";

        Assert.Empty(viewModel.Kits);
        Assert.Equal("No kit matches \"tyranid\".", viewModel.EmptyText);
    }

    [Fact]
    public async Task ClearingTheSearch_ShowsEveryKitAgain_WithTheSameCards()
    {
        LibraryViewModel viewModel = Create();
        await viewModel.RefreshCommand.ExecuteAsync(null);
        KitCardViewModel before = viewModel.Kits[0];

        viewModel.SearchText = "mutant";
        viewModel.SearchText = "";

        Assert.Equal("3 kits", viewModel.Status);
        Assert.Same(before, viewModel.Kits[0]);
    }

    [Fact]
    public async Task Card_ShowsCreatorAndParts()
    {
        LibraryViewModel viewModel = Create();
        await viewModel.RefreshCommand.ExecuteAsync(null);

        Assert.Equal("MakerMoss · 2 parts", viewModel.Kits.Single(kit => kit.Title == "Pike goblins").Details);
        Assert.Equal("1 part", viewModel.Kits.Single(kit => kit.Title == "Mutant").Details);
    }

    [Fact]
    public void EmptyCatalog_SaysThereAreNoKitsYet()
    {
        LibraryViewModel viewModel = Create();

        viewModel.ShowKits();

        Assert.Equal(LibraryStringsNoKits, viewModel.EmptyText);
        Assert.Equal("0 kits", viewModel.Status);
    }

    [Fact]
    public async Task DescribingEverything_FillsTheAiTags()
    {
        var enricher = new FakeEnricher();
        LibraryViewModel viewModel = Create(enricher: enricher);
        await viewModel.RefreshCommand.ExecuteAsync(null);

        viewModel.Queue.AddAllUndescribedCommand.Execute(null);
        await viewModel.Queue.WhenIdle();

        Assert.Equal(["Brass Behemoth", "Mutant", "Pike goblins"], enricher.Asked);
        Assert.Equal("3 kits", viewModel.PageSubtitle);

        // The answers are searchable and offered as tags at once.
        viewModel.SearchText = "Faction of Mutant";
        Assert.Equal(["Mutant"], viewModel.Kits.Select(kit => kit.Title));
        viewModel.SearchText = "";
        TagViewModel faction = viewModel.TagGroups.Single(group => group.Kind == TagKind.Faction).Tags.Single(tag => tag.Name == "Faction of Brass Behemoth");
        faction.ToggleCommand.Execute(null);
        Assert.Equal(["Brass Behemoth"], viewModel.Kits.Select(kit => kit.Title));
    }
    private static string LibraryStringsNoKits => App.Resources.LibraryStrings.NoKits;

    private LibraryViewModel Create(
        string? folder = null,
        FakeEnricher? enricher = null,
        ISystemActions? system = null,
        Core.AppSettings? settings = null,
        IReadOnlyList<string>? sources = null,
        Action<IReadOnlyList<string>>? saveSources = null,
        IAppLog? log = null)
    {
        var worker = new PreviewWorker(_catalog, _store, mainSize: 32, sheetCellSize: 24);
        EnrichmentRunner? CreateRunner()
        {
            return enricher is null
                ? null
                : new EnrichmentRunner(_catalog, enricher, "test", id => EnrichmentRequestBuilder.Build(_catalog, id, _ => null, _ => null));
        }

        return new LibraryViewModel(
            _catalog,
            sources ?? [folder ?? _library.Root],
            worker,
            _covers,
            createEnrichmentRunner: CreateRunner,
            system: system,
            settings: settings,
            saveSources: saveSources)
        {
            Log = log ?? NullAppLog.Instance,
        };
    }

    private sealed class RecordingSystem : ISystemActions
    {
        public string? Revealed { get; private set; }

        public bool OpenInSlicer(IReadOnlyList<string> files)
        {
            return false;
        }

        public void Reveal(string path)
        {
            Revealed = path;
        }

        public void OpenWebPage(string url)
        {
        }

        public Task CopyTextAsync(string text)
        {
            return Task.CompletedTask;
        }
    }

    /// <summary>Remembers what it was asked to load instead of decoding pictures, which needs a UI platform.</summary>
    /// <summary>A clock that only moves when told.</summary>
    private sealed class SteppedTime : TimeProvider
    {
        private long _ticks;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp()
        {
            return _ticks;
        }

        public void Advance(TimeSpan time)
        {
            _ticks += time.Ticks;
        }
    }

    private sealed class RecordingCoverLoader : ICoverLoader
    {
        public List<KitCardViewModel> All { get; } = [];

        public List<KitCardViewModel> Single { get; } = [];

        public void Load(IReadOnlyList<KitCardViewModel> cards)
        {
            lock (All)
            {
                All.AddRange(cards);
            }
        }

        public void LoadOne(KitCardViewModel card)
        {
            lock (Single)
            {
                Single.Add(card);
            }
        }
    }
}
