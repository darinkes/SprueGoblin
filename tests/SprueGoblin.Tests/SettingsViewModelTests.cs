using System.Globalization;
using SprueGoblin.App.Services;
using SprueGoblin.App.ViewModels;
using SprueGoblin.Core;

namespace SprueGoblin.Tests;

public sealed class SettingsViewModelTests
{
    [Fact]
    public async Task AddFolder_AddsEachPickedFolderOnce()
    {
        var settings = new AppSettings { Sources = ["/models/cinder"] };
        SettingsViewModel viewModel = Create(settings, new QueuedPicker("/models/devils", "/models/devils", null));

        await viewModel.AddFolderCommand.ExecuteAsync(null);
        await viewModel.AddFolderCommand.ExecuteAsync(null);
        await viewModel.AddFolderCommand.ExecuteAsync(null);

        Assert.Equal(["/models/cinder", "/models/devils"], viewModel.Sources.Select(source => source.Path));
        Assert.Equal("devils", viewModel.Sources[1].Name);
    }

    [Fact]
    public async Task AddFiles_AddsThePickedModels()
    {
        var viewModel = new SettingsViewModel(new AppSettings(), new QueuedPicker(), new QueuedFilePicker("/downloads/mutant.stl"), defaultSlicer: @"C:\Program Files\Bambu Studio\bambu-studio.exe", sessionFolder: null, _ => { });

        await viewModel.AddFilesCommand.ExecuteAsync(null);

        Assert.Equal(["/downloads/mutant.stl"], viewModel.Sources.Select(source => source.Path));
    }

    [Fact]
    public void RemoveSource_TakesItOut()
    {
        SettingsViewModel viewModel = Create(new AppSettings { Sources = ["/models/cinder", "/models/devils"] });

        viewModel.RemoveSourceCommand.Execute(viewModel.Sources[0]);

        Assert.Equal(["/models/devils"], viewModel.Sources.Select(source => source.Path));
    }

    [Fact]
    public async Task Close_HandsOverTheNewSettings()
    {
        SettingsResult? result = null;
        var settings = new AppSettings { Sources = ["/models/cinder"] };
        var viewModel = new SettingsViewModel(settings, new QueuedPicker("/models/devils"), new QueuedFilePicker("/opt/orca/orca-slicer"), defaultSlicer: @"C:\Program Files\Bambu Studio\bambu-studio.exe", sessionFolder: null, closed => result = closed);
        await viewModel.AddFolderCommand.ExecuteAsync(null);
        await viewModel.ChooseSlicerCommand.ExecuteAsync(null);

        viewModel.CloseCommand.Execute(null);

        Assert.NotNull(result);
        Assert.Equal(["/models/cinder", "/models/devils"], result.Sources);
        Assert.Equal("/opt/orca/orca-slicer", result.SlicerPath);
    }

    [Fact]
    public void Close_HandsOverTheAiServer_Trimmed()
    {
        SettingsResult? result = null;
        var viewModel = new SettingsViewModel(new AppSettings(), new QueuedPicker(), new QueuedFilePicker(), defaultSlicer: @"C:\Program Files\Bambu Studio\bambu-studio.exe", sessionFolder: null, closed => result = closed)
        {
            AiEndpoint = " http://laptop:11434/v1 ",
            AiModel = " qwen3.5:35b-a3b ",
        };

        viewModel.CloseCommand.Execute(null);

        Assert.Equal("http://laptop:11434/v1", result?.AiEndpoint);
        Assert.Equal("qwen3.5:35b-a3b", result?.AiModel);
    }

    [Fact]
    public void EmptyAiFields_SwitchTheAiOff()
    {
        SettingsResult? result = null;
        var settings = new AppSettings { AiEndpoint = "http://laptop:11434/v1", AiModel = "qwen3.5:35b-a3b" };
        var viewModel = new SettingsViewModel(settings, new QueuedPicker(), new QueuedFilePicker(), defaultSlicer: @"C:\Program Files\Bambu Studio\bambu-studio.exe", sessionFolder: null, closed => result = closed);

        viewModel.AiEndpoint = "";
        viewModel.AiModel = "  ";
        viewModel.CloseCommand.Execute(null);

        Assert.Null(result?.AiEndpoint);
        Assert.Null(result?.AiModel);
    }

    [Theory]
    [InlineData("http://laptop:11434/v1", "qwen3.5:35b-a3b", false)]
    [InlineData("", "", false)]
    [InlineData("laptop:11434", "qwen3.5:35b-a3b", true)]
    [InlineData("http://laptop:11434/v1", "", true)]
    public void AnIncompleteAiServer_IsPointedOut(string endpoint, string model, bool hasProblem)
    {
        SettingsViewModel viewModel = Create(new AppSettings());

        viewModel.AiEndpoint = endpoint;
        viewModel.AiModel = model;

        Assert.Equal(hasProblem, viewModel.AiProblem is not null);
    }

    [Fact]
    public void UseDefaultSlicer_ForgetsTheChosenOne()
    {
        SettingsViewModel viewModel = Create(new AppSettings { SlicerPath = "/opt/orca/orca-slicer" });

        viewModel.UseDefaultSlicerCommand.Execute(null);

        Assert.Null(viewModel.SlicerPath);
        Assert.Equal(@"Bambu Studio, found at C:\Program Files\Bambu Studio\bambu-studio.exe", viewModel.SlicerText);
    }

    [Fact]
    public void WithoutAnySlicer_SaysSo()
    {
        var viewModel = new SettingsViewModel(new AppSettings(), new QueuedPicker(), new QueuedFilePicker(), defaultSlicer: null, sessionFolder: null, _ => { });

        Assert.StartsWith("No slicer found", viewModel.SlicerText, StringComparison.Ordinal);
    }

    [Fact]
    public void SessionFolder_IsMentioned()
    {
        var viewModel = new SettingsViewModel(new AppSettings(), new QueuedPicker(), new QueuedFilePicker(), defaultSlicer: @"C:\Program Files\Bambu Studio\bambu-studio.exe", "/tmp/test", _ => { });

        Assert.Contains("/tmp/test", viewModel.SessionNote, StringComparison.Ordinal);
    }

    [Fact]
    public void Languages_OfferTheSystemsLanguageFirst_InItsOwnName()
    {
        SettingsViewModel viewModel = CreateWithLanguages(new AppSettings(), system: "de-DE", current: "de");

        Assert.Equal([null, "en", "de"], viewModel.Languages.Select(choice => choice.Code));
        Assert.Equal("Same as the system (Deutsch)", viewModel.Languages[0].Label);
        Assert.Null(viewModel.SelectedLanguage.Code);
    }

    [Fact]
    public void Languages_StartAtTheSavedChoice()
    {
        SettingsViewModel viewModel = CreateWithLanguages(new AppSettings { Language = "en" }, system: "de-DE", current: "en");

        Assert.Equal("en", viewModel.SelectedLanguage.Code);
        Assert.False(viewModel.NeedsRestart);
    }

    [Fact]
    public void NeedsRestart_OnlyWhenTheChoiceChangesTheLanguage()
    {
        SettingsViewModel viewModel = CreateWithLanguages(new AppSettings(), system: "de-DE", current: "de");

        viewModel.SelectedLanguage = viewModel.Languages.Single(choice => choice.Code == "de");
        Assert.False(viewModel.NeedsRestart);

        viewModel.SelectedLanguage = viewModel.Languages.Single(choice => choice.Code == "en");
        Assert.True(viewModel.NeedsRestart);
    }

    [Fact]
    public void Restart_HandsOverTheLanguageFirst_ThenRestarts()
    {
        List<string> steps = [];
        var viewModel = new SettingsViewModel(
            new AppSettings(),
            new QueuedPicker(),
            new QueuedFilePicker(),
            defaultSlicer: @"C:\Program Files\Bambu Studio\bambu-studio.exe",
            sessionFolder: null,
            result => steps.Add("close " + result.Language),
            CultureInfo.GetCultureInfo("en-GB"),
            CultureInfo.GetCultureInfo("en"),
            () => steps.Add("restart"));
        viewModel.SelectedLanguage = viewModel.Languages.Single(choice => choice.Code == "de");

        viewModel.RestartCommand.Execute(null);

        Assert.Equal(["close de", "restart"], steps);
    }

    private static SettingsViewModel CreateWithLanguages(AppSettings settings, string system, string current)
    {
        return new SettingsViewModel(
            settings,
            new QueuedPicker(),
            new QueuedFilePicker(),
            defaultSlicer: @"C:\Program Files\Bambu Studio\bambu-studio.exe",
            sessionFolder: null,
            _ => { },
            CultureInfo.GetCultureInfo(system),
            CultureInfo.GetCultureInfo(current),
            () => { });
    }

    private static SettingsViewModel Create(AppSettings settings, QueuedPicker? picker = null)
    {
        return new SettingsViewModel(settings, picker ?? new QueuedPicker(), new QueuedFilePicker(), defaultSlicer: @"C:\Program Files\Bambu Studio\bambu-studio.exe", sessionFolder: null, _ => { });
    }

    private sealed class QueuedPicker(params string?[] folders) : IFolderPicker
    {
        private readonly Queue<string?> _folders = new(folders);

        public Task<string?> PickFolderAsync(string title)
        {
            return Task.FromResult(_folders.Count > 0 ? _folders.Dequeue() : null);
        }

        public async Task<IReadOnlyList<string>> PickFoldersAsync(string title)
        {
            return await PickFolderAsync(title) is { } folder ? [folder] : [];
        }
    }

    private sealed class QueuedFilePicker(params string?[] files) : IFilePicker
    {
        private readonly Queue<string?> _files = new(files);

        public Task<string?> PickFileAsync(string title)
        {
            return Task.FromResult(_files.Count > 0 ? _files.Dequeue() : null);
        }

        public async Task<IReadOnlyList<string>> PickModelFilesAsync(string title)
        {
            return await PickFileAsync(title) is { } file ? [file] : [];
        }
    }
}
