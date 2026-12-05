using Avalonia.Media.Imaging;
using SprueGoblin.App.Resources;
using SprueGoblin.App.Services;
using SprueGoblin.App.ViewModels;
using SprueGoblin.Core.Catalog;
using SprueGoblin.Core.Enrichment;
using SprueGoblin.Core.Scanning;
using SprueGoblin.Meshes;
using SprueGoblin.Tests.Enrichment;
using SprueGoblin.Tests.Meshes;
using SprueGoblin.Tests.Scanning;

namespace SprueGoblin.Tests;

public sealed class KitPageViewModelTests : IDisposable
{
    private readonly TemporaryFolder _data = new();
    private readonly TestLibrary _library = new();
    private readonly CatalogDatabase _catalog;
    private readonly PreviewStore _store;
    private readonly FakeSystem _system = new();
    private QueueViewModel? _queue;

    public KitPageViewModelTests()
    {
        _catalog = new CatalogDatabase(_data.Combine("catalog.db"));
        _store = new PreviewStore(_data.Combine("thumbnails"));
    }

    public void Dispose()
    {
        _catalog.Dispose();
        _library.Dispose();
        _data.Dispose();
    }

    [Fact]
    public async Task Page_ShowsWhatIsKnown()
    {
        _library
            .Text("dusk_guard/Pike goblins/README.txt", "Pike goblins by MakerMoss on Thingiverse: https://www.thingiverse.com/thing:1")
            .Text("dusk_guard/Pike goblins/LICENSE.txt", "This thing was created by Thingiverse user MakerMoss, and is licensed under cc.")
            .Add("dusk_guard/Pike goblins/files/Body_1.stl", Cube())
            .Png("dusk_guard/Pike goblins/images/0123456789abcdef0123456789abcdef_preview_featured.jpg");

        KitPageViewModel page = await Open("Pike goblins");

        Assert.Equal("Pike goblins", page.Title);
        Assert.Equal("by MakerMoss · dusk_guard · CC BY", page.Info);
        Assert.Equal("Open on Thingiverse", page.SourceText);
        PartViewModel part = Assert.Single(page.Parts);
        Assert.Equal("Body 1", part.Name);
        Assert.Equal("Torso", part.Labels);
        Assert.Equal("10 × 10 × 10 mm", part.SizeText);
        Assert.Equal("12 triangles", part.TrianglesText);
        Assert.Single(page.Pictures);
    }

    [Fact]
    public async Task UnsupportedParts_AreSelectedAtFirst()
    {
        _library
            .Add("devils/Brass Behemoth/Supported/BB1_Body (Supported).stl", Cube())
            .Add("devils/Brass Behemoth/Unsupported/BB1_Body.stl", Cube(2))
            .Add("devils/Brass Behemoth/Unsupported/BB1_Wing.stl", Cube(3));

        KitPageViewModel page = await Open("Brass Behemoth");

        Assert.Equal(["BB1 Body", "BB1 Wing"], page.Parts.Where(part => part.IsSelected).Select(part => part.Name));
        Assert.False(page.Parts[0].IsSupported, "Unsupported parts come first.");
        Assert.Equal("2 of 3 parts selected", page.SelectionText);
        Assert.Equal("Supported", page.Parts.Single(part => part.IsSupported).Labels.Split(" · ")[^1]);
    }

    [Fact]
    public async Task KitWithSupportedPartsOnly_HasThemAllSelected()
    {
        _library.Add("devils/Scorchbrand/Supported/body.stl", Cube()).Add("devils/Scorchbrand/Supported/wing.stl", Cube(2));

        KitPageViewModel page = await Open("Scorchbrand");

        Assert.All(page.Parts, part => Assert.True(part.IsSelected));
    }

    [Fact]
    public async Task BigKit_StartsWithNothingSelected()
    {
        for (int index = 0; index < 25; index++)
        {
            _library.Add($"cinder/nether_files/bit {index}.stl", Cube(index + 1));
        }

        KitPageViewModel page = await Open("nether files");

        Assert.DoesNotContain(page.Parts, part => part.IsSelected);
        Assert.False(page.OpenInSlicerCommand.CanExecute(null));

        page.SelectUnsupportedPartsCommand.Execute(null);

        Assert.All(page.Parts, part => Assert.True(part.IsSelected));
    }

    [Fact]
    public async Task OpenInSlicer_SendsTheSelectedFiles()
    {
        _library.Add("cinder/Kit/a.stl", Cube()).Add("cinder/Kit/b.stl", Cube(2));
        KitPageViewModel page = await Open("Kit");
        page.Parts[1].IsSelected = false;

        await page.OpenInSlicerCommand.ExecuteAsync(null);

        Assert.Equal([_library.FullPath("cinder/Kit/a.stl")], _system.OpenedInSlicer);
        Assert.Equal("Sent 1 part to the slicer.", page.Message);
    }

    [Fact]
    public async Task OpenInSlicer_WithMixedFileTypes_SendsTheLargestGroup()
    {
        // Bambu Studio refuses to import STL and OBJ files together.
        _library.Add("cinder/Kit/a.stl", Cube()).Add("cinder/Kit/b.STL", Cube(2))
            .Text("cinder/Kit/c.obj", "v 0 0 0\nv 1 0 0\nv 0 1 0\nf 1 2 3\n");
        KitPageViewModel page = await Open("Kit");

        await page.OpenInSlicerCommand.ExecuteAsync(null);

        Assert.Equal([_library.FullPath("cinder/Kit/a.stl"), _library.FullPath("cinder/Kit/b.STL")], _system.OpenedInSlicer);
        Assert.Equal("The slicer takes one file type at a time: sent 2 STL files. 1 part is left; open it separately.", page.Message);
    }

    [Fact]
    public async Task OpenInSlicer_WithoutSlicer_SaysWhatToDo()
    {
        _library.Add("cinder/Kit/a.stl", Cube());
        KitPageViewModel page = await Open("Kit");
        _system.HasSlicer = false;

        await page.OpenInSlicerCommand.ExecuteAsync(null);

        Assert.StartsWith("No slicer found.", page.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ShowInFolder_RevealsTheFirstPart()
    {
        _library.Add("cinder/Kit/files/a.stl", Cube());
        KitPageViewModel page = await Open("Kit");

        page.ShowInFolderCommand.Execute(null);

        Assert.Equal(_library.FullPath("cinder/Kit/files/a.stl"), _system.Revealed);
    }

    [Fact]
    public async Task PartsInAZip_AreUnpackedIntoTheCacheForTheSlicer()
    {
        _library.Add("cinder/Kit/parts.zip", ArchiveTests.Zip(("Arms/Arm.stl", Cube())));
        KitPageViewModel page = await Open("Kit");

        await page.OpenInSlicerCommand.ExecuteAsync(null);

        string sent = Assert.Single(_system.OpenedInSlicer);
        Assert.StartsWith(_data.Combine("archive-cache"), sent, StringComparison.Ordinal);
        Assert.Equal("Arm.stl", Path.GetFileName(sent));
        Assert.Equal(Cube(), File.ReadAllBytes(sent));
        Assert.Equal("Sent 1 part to the slicer.", page.Message);
    }

    [Fact]
    public async Task ShowInFolder_OfAPartInAZip_RevealsTheZip()
    {
        _library.Add("cinder/Kit/parts.zip", ArchiveTests.Zip(("Arm.stl", Cube())));
        KitPageViewModel page = await Open("Kit");

        page.ShowInFolderCommand.Execute(null);

        Assert.Equal(_library.FullPath("cinder/Kit/parts.zip"), _system.Revealed);
    }

    [Fact]
    public async Task Title_CanBeRenamedAndReset()
    {
        _library.Add("cinder/Kit/a.stl", Cube());
        KitPageViewModel page = await Open("Kit");

        page.EditTitleCommand.Execute(null);
        page.TitleDraft = "  My kit ";
        page.SaveTitleCommand.Execute(null);

        Assert.Equal("My kit", page.Title);
        Assert.False(page.IsEditingTitle);
        Assert.Equal("My kit", _catalog.GetKit(page.Kit.Id)!.DisplayTitle);

        page.EditTitleCommand.Execute(null);
        page.TitleDraft = "";
        page.SaveTitleCommand.Execute(null);

        Assert.Equal("Kit", page.Title);
        Assert.Null(_catalog.GetKit(page.Kit.Id)!.UserTitle);
    }

    [Fact]
    public async Task Tags_AreAddedOnceAndRemoved()
    {
        _library.Add("cinder/Kit/a.stl", Cube());
        KitPageViewModel page = await Open("Kit");

        page.NewTag = " Kiln ";
        page.AddTagCommand.Execute(null);
        page.NewTag = "kiln";
        page.AddTagCommand.Execute(null);

        Assert.Equal(["Kiln"], page.Tags);
        Assert.Equal("", page.NewTag);
        Assert.Equal(["Kiln"], _catalog.GetTags(page.Kit.Id));

        page.RemoveTagCommand.Execute("Kiln");

        Assert.Empty(_catalog.GetTags(page.Kit.Id));
    }

    [Fact]
    public async Task ExistingTags_AreSuggested_AndNarrowedByWhatIsTyped()
    {
        _library.Add("cinder/Kit/a.stl", Cube()).Add("cinder/Other/b.stl", Cube(2));
        KitPageViewModel page = await Open("Kit");
        long other = _catalog.Search("").Single(kit => kit.Title == "Other").Id;
        _catalog.AddUserTag([other], "to paint");
        _catalog.AddUserTag([other], "printed");
        _catalog.SetUserTagTone("printed", "Gold");
        page = new KitPageViewModel(_catalog, page.Kit.Id, _store, new NoImages(), _system, () => { });

        Assert.Equal(["printed", "to paint"], page.SuggestedTags.Select(tag => tag.Name));
        page.NewTag = "pai";
        Assert.Equal(["to paint"], page.SuggestedTags.Select(tag => tag.Name));

        page.AddSuggestedTagCommand.Execute("to paint");

        Assert.Equal(["to paint"], page.Tags);
        Assert.Equal("", page.NewTag);
        Assert.Equal(["printed"], page.SuggestedTags.Select(tag => tag.Name));
        Assert.Equal(TagTone.Gold, page.SuggestedTags[0].Tone);
        Assert.Equal(TagTone.Outline, Assert.Single(page.TagChips).Tone);
    }

    [Fact]
    public async Task Close_GoesBackToTheLibrary()
    {
        _library.Add("cinder/Kit/a.stl", Cube());
        bool closed = false;
        KitPageViewModel page = await Open("Kit", () => closed = true);

        page.CloseCommand.Execute(null);

        Assert.True(closed);
    }

    [Fact]
    public async Task WithoutAQueue_ThereIsNothingToDescribe()
    {
        _library.Add("cinder/Kit/a.stl", Cube());

        KitPageViewModel page = await Open("Kit");

        Assert.False(page.CanDescribe);
        Assert.False(page.ShowsAi);
    }

    [Fact]
    public async Task Describe_ShowsTheAnswer()
    {
        _library
            .Add("dusk_guard/Pike goblins/files/Body_1.stl", Cube())
            .Add("dusk_guard/Pike goblins/files/thing.stl", Cube(2));
        var enricher = new FakeEnricher
        {
            Answer = _ => new KitEnrichment("Dusk Guard", "Infantry", "Pike Goblins", "Five soldiers.", ["nettle", "blade"], IsNsfw: false, 0.7,
                [new PartEnrichment("files/Body_1.stl", PartRole.Weapon, "A bloated torso."), new PartEnrichment("files/thing.stl", PartRole.Backpack, "A pack.")]),
        };
        KitPageViewModel page = await Open("Pike goblins", queue: Queue(enricher));
        Assert.True(page.ShowsAi);
        Assert.False(page.HasEnrichment);

        page.DescribeCommand.Execute(null);
        await _queue!.WhenIdle();

        Assert.True(page.HasEnrichment);
        Assert.False(page.IsInQueue);
        Assert.Equal("Dusk Guard · Infantry · stands in for Pike Goblins", page.AiFacts);
        Assert.Equal("Five soldiers.", page.AiDescription);
        Assert.Equal(["nettle", "blade"], page.AiTags);
        Assert.Contains("fake-model", page.AiNote, StringComparison.Ordinal);

        // The name says torso, so that stays; a part whose name says nothing takes the model's word.
        PartViewModel body = page.Parts.Single(part => part.PathInKit == "files/Body_1.stl");
        Assert.Equal("Torso", body.Labels);
        Assert.Contains("A bloated torso.", body.ToolTipText, StringComparison.Ordinal);
        Assert.Equal("Backpack", page.Parts.Single(part => part.PathInKit == "files/thing.stl").Labels);
    }

    [Fact]
    public async Task DescribeFailing_SaysWhy()
    {
        _library.Add("cinder/Kit/a.stl", Cube());
        KitPageViewModel page = await Open("Kit", queue: Queue(new FakeEnricher { FailFor = ["Kit"] }));

        page.DescribeCommand.Execute(null);
        await _queue!.WhenIdle();

        Assert.False(page.HasEnrichment);
        Assert.True(page.HasFailed);
        Assert.Contains("No answer for Kit.", page.QueueStateText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WithoutAnAiServer_TheKitWaitsInTheQueue()
    {
        _library.Add("cinder/Kit/a.stl", Cube());
        KitPageViewModel page = await Open("Kit", queue: Queue(enricher: null));

        page.DescribeCommand.Execute(null);

        Assert.True(page.IsQueued);
        Assert.False(page.HasAi);
        Assert.Equal(KitStrings.QueuedWithoutAi, page.QueueStateText);

        page.RemoveFromQueueCommand.Execute(null);
        Assert.False(page.IsInQueue);
    }

    [Fact]
    public async Task AStoredAnswer_ShowsEvenWithoutAQueue()
    {
        _library.Add("cinder/Kit/a.stl", Cube());
        KitPageViewModel first = await Open("Kit", queue: Queue(new FakeEnricher()));
        first.DescribeCommand.Execute(null);
        await _queue!.WhenIdle();

        var again = new KitPageViewModel(_catalog, first.Kit.Id, _store, new NoImages(), _system, () => { });

        Assert.True(again.ShowsAi);
        Assert.False(again.CanDescribe);
        Assert.Equal("Faction of Kit · Infantry", again.AiFacts);
    }

    [Fact]
    public async Task ACorrection_ShowsAtOnce_AndOutlivesDescribingAgain()
    {
        _library.Add("goblins/Spear goblins/files/Body_1.stl", Cube());
        var enricher = new FakeEnricher
        {
            Answer = _ => new KitEnrichment("Goblin Warband", "Infantry", "Spear Goblins", "Five goblins.", ["moon", "spear"], IsNsfw: false, 0.7, []),
        };
        KitPageViewModel page = await Open("Spear goblins", queue: Queue(enricher));
        page.DescribeCommand.Execute(null);
        await _queue!.WhenIdle();

        page.EditAnswerCommand.Execute(null);
        Assert.True(page.IsEditingAnswer);
        Assert.Equal(("Goblin Warband", "Infantry", "Spear Goblins", "Five goblins."), (page.FactionDraft, page.UnitTypeDraft?.Key, page.ProxyDraft, page.DescriptionDraft));
        Assert.Equal([("moon", true), ("spear", true)], page.TagDrafts.Select(tag => (tag.Name, tag.IsKept)));
        Assert.Contains("Clockwork Legion", page.FactionChoices);

        page.FactionDraft = "clockwork legion";
        page.TagDrafts.Single(tag => tag.Name == "spear").IsKept = false;
        page.SaveAnswerCommand.Execute(null);

        Assert.False(page.IsEditingAnswer);
        Assert.True(page.IsCorrected);
        Assert.Equal("Clockwork Legion · Infantry · stands in for Spear Goblins", page.AiFacts);
        Assert.Equal(["moon"], page.AiTags);
        AnswerEdits stored = _catalog.GetAnswerEdits(page.Kit.Id);
        Assert.Equal(("Clockwork Legion", null, null, null), (stored.Faction, stored.UnitType, stored.ProxyFor, stored.Description));

        page.DescribeCommand.Execute(null);
        await _queue.WhenIdle();

        Assert.Equal("Clockwork Legion · Infantry · stands in for Spear Goblins", page.AiFacts);
        Assert.Equal(["moon"], page.AiTags);
    }

    [Fact]
    public async Task WhatTheAiWasAsked_IsShown_AndCanBeCopied()
    {
        _library.Add("cinder/Kit/a.stl", Cube());
        KitPageViewModel page = await Open("Kit", queue: Queue(new FakeEnricher()));
        Assert.False(page.HasAiExchange);

        page.DescribeCommand.Execute(null);
        await _queue!.WhenIdle();

        Assert.True(page.HasAiExchange);
        Assert.Contains("Question:\n", page.AiExchangeText, StringComparison.Ordinal);
        Assert.Contains("Title: Kit", page.AiExchangeText, StringComparison.Ordinal);
        Assert.False(page.IsAiExchangeCopied);

        await page.CopyAiExchangeCommand.ExecuteAsync(null);

        Assert.Equal(page.AiExchangeText, _system.Copied);
        Assert.True(page.IsAiExchangeCopied);
    }

    [Fact]
    public async Task AnAnswerFromBeforeTheQuestionsWereKept_ShowsNoQuestion()
    {
        _library.Add("cinder/Kit/a.stl", Cube());
        KitPageViewModel page = await Open("Kit", queue: Queue(new FakeEnricher()));
        var old = new KitEnrichment("Kiln", "Monster", "", "", [], IsNsfw: false, 0.5, []);
        _catalog.SaveEnrichment(page.Kit.Id, "test", "old-model", old, DateTimeOffset.UnixEpoch);

        page = new KitPageViewModel(_catalog, page.Kit.Id, _store, new NoImages(), _system, () => { }, _queue);

        Assert.True(page.HasEnrichment);
        Assert.False(page.HasAiExchange);
        Assert.Null(page.AiExchangeText);
    }

    [Fact]
    public async Task AnAnswerToAnOlderQuestion_IsPointedOut_UntilDescribedAgain()
    {
        _library.Add("cinder/Kit/a.stl", Cube());
        KitPageViewModel page = await Open("Kit", queue: Queue(new FakeEnricher()));
        var old = new KitEnrichment("Kiln", "Monster", "", "", [], IsNsfw: false, 0.5, []);
        _catalog.SaveEnrichment(page.Kit.Id, "test", "old-model", old, DateTimeOffset.UnixEpoch, promptVersion: 0);
        page = new KitPageViewModel(_catalog, page.Kit.Id, _store, new NoImages(), _system, () => { }, _queue);
        Assert.True(page.IsAnswerOutdated);

        page.DescribeCommand.Execute(null);
        await _queue!.WhenIdle();

        Assert.False(page.IsAnswerOutdated);
    }

    [Fact]
    public async Task UseTheAiAnswer_DropsTheCorrections()
    {
        _library.Add("cinder/Kit/a.stl", Cube());
        KitPageViewModel page = await Open("Kit", queue: Queue(new FakeEnricher()));
        page.DescribeCommand.Execute(null);
        await _queue!.WhenIdle();
        Assert.False(page.UseAiAnswerCommand.CanExecute(null));
        page.EditAnswerCommand.Execute(null);
        page.DescriptionDraft = "Mine.";
        page.SaveAnswerCommand.Execute(null);
        Assert.Equal("Mine.", page.AiDescription);

        page.UseAiAnswerCommand.Execute(null);

        Assert.False(page.IsCorrected);
        Assert.NotEqual("Mine.", page.AiDescription);
        Assert.True(_catalog.GetAnswerEdits(page.Kit.Id).IsEmpty);
    }

    [Fact]
    public async Task AKitTheAiNeverSaw_CanBeTold_WhatItIs()
    {
        _library.Add("cinder/Kit/a.stl", Cube());
        KitPageViewModel page = await Open("Kit");
        Assert.False(page.ShowsAi);

        page.EditAnswerCommand.Execute(null);
        Assert.Equal(("", KitStrings.NoUnitType), (page.UnitTypeChoices[0].Key, page.UnitTypeChoices[0].Name));
        Assert.Equal("", page.UnitTypeDraft?.Key);
        page.UnitTypeDraft = page.UnitTypeChoices.Single(choice => choice.Key == "Monster");
        page.SaveAnswerCommand.Execute(null);

        Assert.True(page.ShowsAi);
        Assert.Equal("Monster", page.AiFacts);
        Assert.Equal("Monster", _catalog.Search("").Single().UnitType);
    }

    [Fact]
    public async Task CancellingACorrection_ChangesNothing()
    {
        _library.Add("cinder/Kit/a.stl", Cube());
        KitPageViewModel page = await Open("Kit");
        page.EditAnswerCommand.Execute(null);
        page.FactionDraft = "Orcs";

        page.CancelAnswerEditCommand.Execute(null);

        Assert.False(page.IsEditingAnswer);
        Assert.False(page.IsCorrected);
        Assert.True(_catalog.GetAnswerEdits(page.Kit.Id).IsEmpty);
    }

    private static byte[] Cube(float size = 10)
    {
        return MeshFiles.BinaryStl([.. Shapes.Cube(size).Triangles()]);
    }

    [Fact]
    public async Task TurningAPart_DrawsItAgainTurned_AndRemembersIt()
    {
        // A mesh exported with Y up lies on its back; a quarter turn about X stands it up.
        var scale = new System.Numerics.Vector3(10, 20, 30);
        Triangle[] plank = [.. Shapes.Cube(1).Triangles().Select(triangle => new Triangle(triangle.A * scale, triangle.B * scale, triangle.C * scale))];
        _library.Add("wild/Kit/plank.stl", MeshFiles.BinaryStl(plank));
        KitPageViewModel page = await Open("Kit");
        PartViewModel part = Assert.Single(page.Parts);
        Assert.Equal(Texts.Format(KitStrings.PartSize, 10f, 20f, 30f), part.SizeText);
        List<string> turned = [];
        page.PartTurned += turned.Add;

        await page.TurnPartCommand.ExecuteAsync(part);

        Assert.Equal([part.File.Fingerprint], turned);

        Assert.Equal(1, part.QuarterTurns);
        Assert.False(part.IsTurning);
        Assert.Equal(Texts.Format(KitStrings.PartSize, 10f, 30f, 20f), part.SizeText);
        Assert.Equal(1, _catalog.GetMeshTurns()[part.File.Fingerprint]);
        Assert.True(_store.Has(part.File.Fingerprint));

        KitPageViewModel again = await Open("Kit");
        Assert.Equal(1, Assert.Single(again.Parts).QuarterTurns);
    }

    private async Task<KitPageViewModel> Open(string title, Action? close = null, Func<QueueViewModel>? queue = null)
    {
        await new LibraryScanner(_catalog).ScanAsync(_library.Root, progress: null, CancellationToken.None);
        var worker = new PreviewWorker(_catalog, _store, mainSize: 32, sheetCellSize: 24);
        await worker.RunAsync(progress: null, CancellationToken.None);
        long kitId = _catalog.Search("").Single(kit => kit.Title == title).Id;
        _queue = queue?.Invoke();
        return new KitPageViewModel(_catalog, kitId, _store, new NoImages(), _system, close ?? (() => { }), _queue, () => Enrichment.EnrichmentPromptTests.Guide, worker, _data.Combine("archive-cache"));
    }

    /// <summary>Makes the queue once the library is scanned; without an enricher there is no AI server.</summary>
    private Func<QueueViewModel> Queue(FakeEnricher? enricher)
    {
        return () =>
        {
            var queue = new EnrichmentQueue(_catalog, () => enricher is null
                ? null
                : new EnrichmentRunner(_catalog, enricher, "test", id => EnrichmentRequestBuilder.Build(_catalog, id, _ => null, _ => null)));
            return new QueueViewModel(queue, _catalog, summary => new KitCardViewModel(summary), new NoCovers(), _ => { });
        };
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

    private sealed class NoImages : IImageLoader
    {
        public Task<Bitmap?> LoadAsync(string path, int width, CancellationToken cancellationToken)
        {
            return Task.FromResult<Bitmap?>(null);
        }
    }

    private sealed class FakeSystem : ISystemActions
    {
        public bool HasSlicer { get; set; } = true;

        public List<string> OpenedInSlicer { get; } = [];

        public string? Revealed { get; private set; }

        public bool OpenInSlicer(IReadOnlyList<string> files)
        {
            if (HasSlicer)
            {
                OpenedInSlicer.AddRange(files);
            }

            return HasSlicer;
        }

        public void Reveal(string path)
        {
            Revealed = path;
        }

        public void OpenWebPage(string url)
        {
        }

        public string? Copied { get; private set; }

        public Task CopyTextAsync(string text)
        {
            Copied = text;
            return Task.CompletedTask;
        }
    }
}
