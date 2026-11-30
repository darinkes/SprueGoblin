using SprueGoblin.App.Services;
using SprueGoblin.App.ViewModels;
using SprueGoblin.Core;
using SprueGoblin.Core.Catalog;
using SprueGoblin.Meshes;

namespace SprueGoblin.Tests;

public sealed class MainWindowViewModelTests : IDisposable
{
    private readonly TemporaryFolder _data = new();
    private readonly CatalogDatabase _catalog;
    private readonly PreviewWorker _worker;

    public MainWindowViewModelTests()
    {
        _catalog = new CatalogDatabase(_data.Combine("catalog.db"));
        _worker = new PreviewWorker(_catalog, new PreviewStore(_data.Combine("thumbnails")));
    }

    public void Dispose()
    {
        _catalog.Dispose();
        _data.Dispose();
    }

    [Fact]
    public void WithoutSources_TheEmptyLibraryShows()
    {
        // No first-run screen: the user adds folders and files to the empty library.
        var viewModel = new MainWindowViewModel([], CreateLibrary);

        Assert.NotNull(viewModel.Library);
        Assert.True(viewModel.Library.IsLibraryEmpty);
        Assert.True(viewModel.HasLibraryFolders);
    }

    [Fact]
    public async Task ChangedSourcesInTheSettings_StartTheLibraryOver()
    {
        string folder = _data.Combine("models");
        Directory.CreateDirectory(folder);
        var settings = new AppSettings();
        MainWindowViewModel viewModel = null!;
        viewModel = new MainWindowViewModel(
            [],
            CreateLibrary,
            close => new SettingsViewModel(settings, new NoPicker(), new NoPicker(), slicerFound: true, sessionFolder: null, close),
            result => result.Sources);
        LibraryViewModel before = viewModel.Library!;
        viewModel.OpenSettingsCommand.Execute(null);
        viewModel.CurrentSettings!.Sources.Add(new SourceViewModel(folder));

        viewModel.CurrentSettings.CloseCommand.Execute(null);

        // The new library scans at once; the catalog must outlive that scan.
        await viewModel.Library!.RefreshCommand.ExecutionTask!;
        Assert.NotSame(before, viewModel.Library);
        Assert.Equal([folder], viewModel.Library!.Sources);
        Assert.Null(viewModel.CurrentSettings);
    }

    private LibraryViewModel CreateLibrary(IReadOnlyList<string> sources)
    {
        return new LibraryViewModel(_catalog, sources, _worker, new NoCovers());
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
