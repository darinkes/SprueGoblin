using SprueGoblin.App.Resources;
using SprueGoblin.App.Services;
using SprueGoblin.App.ViewModels;
using SprueGoblin.Core.Catalog;
using SprueGoblin.Core.Enrichment;
using SprueGoblin.Core.Scanning;
using SprueGoblin.Tests.Enrichment;

namespace SprueGoblin.Tests;

public sealed class QueueViewModelTests : IDisposable
{
    private static readonly DateTimeOffset s_scannedAt = new(2026, 11, 1, 12, 0, 0, TimeSpan.Zero);

    private readonly TemporaryFolder _folder = new();
    private readonly CatalogDatabase _catalog;
    private readonly Dictionary<long, KitCardViewModel> _cards = [];
    private readonly List<long> _opened = [];
    private readonly long[] _kits;

    public QueueViewModelTests()
    {
        _catalog = new CatalogDatabase(_folder.Combine("catalog.db"));
        string[] titles = ["a", "b", "c"];
        _catalog.SaveScan(_folder.Combine("library"), [.. titles.Select(title =>
        {
            var file = new LibraryFile($"cinder/{title}/body.stl", 1000, DateTime.UnixEpoch, FileKind.BinaryStl, 12, $"fp-{title}");
            return new Kit($"cinder/{title}", "cinder", title, IsLooseFile: false, new SourceInfo(), null, [new KitFile(file)]);
        })], s_scannedAt);
        IReadOnlyList<KitSummary> saved = _catalog.Search("");
        _kits = [.. titles.Select(title => saved.Single(kit => kit.Title == title).Id)];
    }

    public void Dispose()
    {
        _catalog.Dispose();
        _folder.Dispose();
    }

    [Fact]
    public async Task Items_ShowWhatWaitsAndWhatFailed()
    {
        // Once "b" is asked about, the rows are refreshed and stay as they are while "b" is held.
        var hold = new TaskCompletionSource();
        var askedAboutB = new TaskCompletionSource();
        var enricher = new FakeEnricher
        {
            FailFor = ["a"],
            BeforeAnswer = (title, token) =>
            {
                if (title != "b")
                {
                    return Task.CompletedTask;
                }

                askedAboutB.SetResult();
                return hold.Task.WaitAsync(token);
            },
        };
        (QueueViewModel viewModel, EnrichmentQueue queue) = Create(enricher);

        viewModel.Add([.. _kits]);
        await askedAboutB.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        Assert.Equal(["a", "b", "c"], viewModel.Items.Select(item => item.Title));
        QueueItemViewModel failed = viewModel.Items[0];
        Assert.True(failed.HasFailed);
        Assert.Equal("No answer for a.", failed.Problem);
        Assert.True(viewModel.Items[1].IsRunning);
        Assert.True(viewModel.Items[2].IsWaiting);
        Assert.Equal("cinder", viewModel.Items[2].Subtitle);
        Assert.Contains("fake-model", viewModel.ProgressText, StringComparison.Ordinal);

        hold.SetResult();
        await queue.Idle;
        Assert.Equal(["a"], viewModel.Items.Select(item => item.Title));
    }

    [Fact]
    public async Task Items_ShareTheLibrarysCards()
    {
        (QueueViewModel viewModel, EnrichmentQueue queue) = Create(enricher: null);

        viewModel.Add([_kits[0]]);
        await queue.Idle;

        Assert.Same(_cards[_kits[0]], viewModel.Items[0].Card);
    }

    [Fact]
    public async Task RemoveAndOpen_ActOnTheirKit()
    {
        (QueueViewModel viewModel, EnrichmentQueue queue) = Create(enricher: null);
        viewModel.Add([_kits[0], _kits[1]]);
        await queue.Idle;

        viewModel.Items[1].OpenCommand.Execute(null);
        viewModel.Items[0].RemoveCommand.Execute(null);

        Assert.Equal([_kits[1]], _opened);
        Assert.Equal(["b"], viewModel.Items.Select(item => item.Title));
    }

    [Fact]
    public async Task WithoutAi_SaysWhyNothingRuns()
    {
        (QueueViewModel viewModel, EnrichmentQueue queue) = Create(enricher: null);

        viewModel.Add([_kits[0]]);
        await queue.Idle;

        Assert.False(viewModel.HasAi);
        Assert.Equal(App.Resources.LibraryStrings.QueueNoAi, viewModel.ProgressText);
    }

    [Fact]
    public async Task AddAllUndescribed_QueuesEveryKitWithoutAnAnswer()
    {
        (QueueViewModel viewModel, EnrichmentQueue queue) = Create(enricher: null);

        viewModel.AddAllUndescribedCommand.Execute(null);
        await queue.Idle;

        Assert.Equal(3, viewModel.Count);
    }

    [Fact]
    public async Task Clear_EmptiesTheQueue_AndIsOnlyThereWithKitsInIt()
    {
        (QueueViewModel viewModel, EnrichmentQueue queue) = Create(enricher: null);
        Assert.False(viewModel.ClearCommand.CanExecute(null));
        viewModel.AddAllUndescribedCommand.Execute(null);
        await queue.Idle;
        Assert.True(viewModel.ClearCommand.CanExecute(null));

        viewModel.ClearCommand.Execute(null);

        Assert.Equal(0, viewModel.Count);
        Assert.False(viewModel.ClearCommand.CanExecute(null));
    }

    [Fact]
    public async Task PauseAndResume_FollowTheQueue()
    {
        var hold = new TaskCompletionSource();
        (QueueViewModel viewModel, EnrichmentQueue queue) = Create(new FakeEnricher { BeforeAnswer = (_, token) => hold.Task.WaitAsync(token) });
        viewModel.Add([_kits[0]]);
        Assert.True(viewModel.PauseCommand.CanExecute(null));

        viewModel.PauseCommand.Execute(null);
        await queue.Idle;

        Assert.True(viewModel.IsPaused);
        Assert.True(viewModel.ResumeCommand.CanExecute(null));
        Assert.False(viewModel.PauseCommand.CanExecute(null));

        hold.SetResult();
        viewModel.ResumeCommand.Execute(null);
        await queue.Idle;
        Assert.False(viewModel.HasItems);
    }

    [Fact]
    public async Task AnAiThatStartsFirst_SaysSo_UntilTheFirstKitIsDone()
    {
        // The built-in AI's very first start took 137 s; without a word the first kit looks stuck.
        var asked = new TaskCompletionSource();
        var hold = new TaskCompletionSource();
        var enricher = new FakeEnricher
        {
            IsReady = false,
            BeforeAnswer = (_, token) =>
            {
                asked.TrySetResult();
                return hold.Task.WaitAsync(token);
            },
        };
        (QueueViewModel viewModel, EnrichmentQueue queue) = Create(enricher);

        viewModel.Add([_kits[0], _kits[1]]);
        await asked.Task;

        Assert.Equal(Texts.Format(App.Resources.LibraryStrings.QueueStartingAi, "fake-model"), viewModel.ProgressText);

        enricher.IsReady = true;
        hold.SetResult();
        await queue.Idle;
        Assert.DoesNotContain("first start", viewModel.ProgressText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AServiceAtItsRequestLimit_SaysSo_WhileTheQueueWaits()
    {
        // OpenRouter lets a new account ask 20 times a minute; the queue then waits, and without a word it looks stuck.
        var asked = new TaskCompletionSource();
        var hold = new TaskCompletionSource();
        var enricher = new FakeEnricher
        {
            BeforeAnswer = (_, token) =>
            {
                asked.TrySetResult();
                return hold.Task.WaitAsync(token);
            },
        };
        (QueueViewModel viewModel, EnrichmentQueue queue) = Create(enricher);
        viewModel.Add([_kits[0]]);
        await asked.Task;

        enricher.SetWaiting(true);
        Assert.Equal(Texts.Format(App.Resources.LibraryStrings.QueueWaitingForLimit, "fake-model", 0, 1), viewModel.ProgressText);

        enricher.SetWaiting(false);
        Assert.DoesNotContain("request limit", viewModel.ProgressText, StringComparison.Ordinal);
        hold.SetResult();
        await queue.Idle;
    }

    private (QueueViewModel ViewModel, EnrichmentQueue Queue) Create(FakeEnricher? enricher)
    {
        var queue = new EnrichmentQueue(_catalog, () => enricher is null
            ? null
            : new EnrichmentRunner(_catalog, enricher, "test", id => EnrichmentRequestBuilder.Build(_catalog, id, _ => null, _ => null)));
        var viewModel = new QueueViewModel(queue, _catalog, CardFor, new NoCovers(), _opened.Add);
        return (viewModel, queue);
    }

    private KitCardViewModel CardFor(KitSummary summary)
    {
        if (!_cards.TryGetValue(summary.Id, out KitCardViewModel? card))
        {
            card = new KitCardViewModel(summary);
            _cards[summary.Id] = card;
        }

        return card;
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
