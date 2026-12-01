using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using SprueGoblin.App.Services;
using SprueGoblin.App.ViewModels;
using SprueGoblin.Core;
using SprueGoblin.Core.Platform;
using SprueGoblin.Enrichment.BuiltIn;

namespace SprueGoblin.Tests;

public sealed class BuiltInAiSettingsTests : IDisposable
{
    private static readonly VideoCard s_card = new("NVIDIA GeForce RTX 2080 Ti", 11L << 30, GpuVendor.Nvidia);

    private readonly TemporaryFolder _folder = new();
    private readonly Dictionary<string, byte[]> _served = [];

    public void Dispose()
    {
        _folder.Dispose();
    }

    [Fact]
    public async Task Download_MakesTheBuiltInAiReady_AndRemoveTakesItAway()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The built-in AI downloads a server for Windows only so far.");
        await using BuiltInAiService service = Service(s_card);
        using var viewModel = new BuiltInAiViewModel(service, new Always(true));
        Assert.Equal("NVIDIA GeForce RTX 2080 Ti · 11 GB", viewModel.CardText);
        Assert.Null(viewModel.CardWarning);
        Assert.True(viewModel.CanDownload);

        Task done = Finished(service);
        viewModel.DownloadCommand.Execute(null);
        await done;

        Assert.True(viewModel.IsInstalled);
        Assert.False(viewModel.CanDownload);
        Assert.Null(viewModel.Problem);
        Assert.NotNull(service.CreateEnricher());

        await viewModel.RemoveCommand.ExecuteAsync(null);

        Assert.False(viewModel.IsInstalled);
        Assert.Null(service.CreateEnricher());
    }

    [Fact]
    public async Task ASmallCard_GetsAWarning()
    {
        await using BuiltInAiService service = Service(new VideoCard("NVIDIA GeForce RTX 3060 Ti", 8L << 30, GpuVendor.Nvidia));
        using var viewModel = new BuiltInAiViewModel(service, null);

        Assert.StartsWith("The model runs best on a graphics card with 10 GB or more.", viewModel.CardWarning, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WithoutAPinnedBuild_TheSettingsPointToOllama()
    {
        await using var service = new BuiltInAiService(null, s_card, new HttpClient());
        using var viewModel = new BuiltInAiViewModel(service, null);

        Assert.False(viewModel.IsAvailable);
        Assert.False(viewModel.CanDownload);
        Assert.Contains("Ollama", viewModel.SizeText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheChoice_IsHandedBack()
    {
        await using BuiltInAiService service = Service(s_card);
        SettingsResult? result = null;
        var settings = new SettingsViewModel(new AppSettings { UseBuiltInAi = true }, new NoPicker(), new NoPicker(), null, null, closed => result = closed, builtInAi: service);
        Assert.True(settings.UseBuiltInAi);

        settings.UseOwnServer = true;
        settings.CloseCommand.Execute(null);

        Assert.False(result!.UseBuiltInAi);
    }

    private static Task Finished(BuiltInAiService service)
    {
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        service.Changed += () =>
        {
            if (!service.IsInstalling && (service.IsInstalled || service.Problem is not null))
            {
                finished.TrySetResult();
            }
        };
        return finished.Task.WaitAsync(TimeSpan.FromSeconds(30));
    }

    private BuiltInAiService Service(VideoCard card)
    {
        var http = new HttpClient(new Server(_served));
        DownloadFile server = Serve("llama-bin-win-cuda-x64.zip", Zip("llama-server.exe"));
        DownloadFile model = Serve("model.gguf", "model"u8.ToArray());
        DownloadFile projector = Serve("mmproj.gguf", "eyes"u8.ToArray());
        var installer = new BuiltInAiInstaller(new FileDownloader(http), _folder.Combine("ai"), [server], [model, projector]);
        return new BuiltInAiService(installer, card, http);
    }

    private DownloadFile Serve(string name, byte[] content)
    {
        var url = new Uri($"https://example.org/{name}");
        _served[url.ToString()] = content;
        return new DownloadFile(name, url, content.Length, Convert.ToHexStringLower(SHA256.HashData(content)));
    }

    private static byte[] Zip(string entry)
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            using var writer = new StreamWriter(archive.CreateEntry(entry).Open());
            writer.Write("server");
        }

        return stream.ToArray();
    }

    private sealed class Always(bool answer) : IConfirmDialog
    {
        public Task<bool> ConfirmAsync(string title, string message, string confirmText, bool isDestructive = false)
        {
            return Task.FromResult(answer);
        }
    }

    private sealed class Server(Dictionary<string, byte[]> files) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(files[request.RequestUri!.ToString()]) });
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
}
