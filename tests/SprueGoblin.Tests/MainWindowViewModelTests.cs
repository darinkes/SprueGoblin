using SprueGoblin.App.ViewModels;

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
    public void LibrarySummary_WithSeveralFolders_CountsAndNamesThem()
    {
        var viewModel = new MainWindowViewModel(["/models/cinder", "/models/devils"]);

        Assert.Equal("2 model folders: /models/cinder, /models/devils", viewModel.LibrarySummary);
    }
}
