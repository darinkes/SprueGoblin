using SprueGoblin.App.Services;
using SprueGoblin.App.ViewModels;
using SprueGoblin.Core.Catalog;
using SprueGoblin.Meshes;

namespace SprueGoblin.Tests;

public sealed class MainWindowViewModelTests
{
    [Fact]
    public void LibrarySummary_WithoutFolder_SaysNoneIsChosen()
    {
        var viewModel = new MainWindowViewModel([]);

        Assert.Equal("No model folder chosen yet.", viewModel.LibrarySummary);
    }

    [Fact]
    public void LibrarySummary_WithOneFolder_NamesIt()
    {
        var viewModel = new MainWindowViewModel(["/models/cinder"]);

        Assert.Equal("Model folder: /models/cinder", viewModel.LibrarySummary);
    }

    [Fact]
    public async Task ChoosingAFolder_SavesItAndShowsTheLibrary()
    {
        List<IReadOnlyList<string>> saved = [];
        using var data = new TemporaryFolder();
        using var catalog = new CatalogDatabase(data.Combine("catalog.db"));
        var worker = new PreviewWorker(catalog, new PreviewStore(data.Combine("thumbnails")));
        var viewModel = new MainWindowViewModel(
            [],
            folders => new LibraryViewModel(catalog, folders, worker, new NoCovers()),
            new FixedFolderPicker(data.Path),
            saved.Add);

        await viewModel.ChooseLibraryFolderCommand.ExecuteAsync(null);
        await viewModel.Library!.RefreshCommand.ExecutionTask!;

        Assert.Equal([data.Path], Assert.Single(saved));
        Assert.True(viewModel.HasLibraryFolders);
        Assert.NotNull(viewModel.Library);
    }

    [Fact]
    public async Task CancellingThePicker_ChangesNothing()
    {
        var viewModel = new MainWindowViewModel([], folderPicker: new FixedFolderPicker(null), saveFolders: _ => Assert.Fail("Nothing should be saved."));

        await viewModel.ChooseLibraryFolderCommand.ExecuteAsync(null);

        Assert.False(viewModel.HasLibraryFolders);
        Assert.Null(viewModel.Library);
    }

    [Fact]
    public void LibrarySummary_WithSeveralFolders_CountsAndNamesThem()
    {
        var viewModel = new MainWindowViewModel(["/models/cinder", "/models/devils"]);

        Assert.Equal("2 model folders: /models/cinder, /models/devils", viewModel.LibrarySummary);
    }

    private sealed class FixedFolderPicker(string? folder) : IFolderPicker
    {
        public Task<string?> PickFolderAsync(string title)
        {
            return Task.FromResult(folder);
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
