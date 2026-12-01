using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using SprueGoblin.Core.Platform;
using SprueGoblin.Enrichment.BuiltIn;

namespace SprueGoblin.Tests.Enrichment;

public sealed class BuiltInAiInstallerTests : IDisposable
{
    private readonly TemporaryFolder _folder = new();
    private readonly Dictionary<string, byte[]> _served = [];

    public void Dispose()
    {
        _folder.Dispose();
    }

    [Fact]
    public async Task Install_UnpacksTheServer_AndPlacesTheModel()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The built-in AI downloads a server for Windows only so far.");
        BuiltInAiInstaller installer = Installer();
        Assert.Null(installer.InstalledFiles());
        List<BuiltInAiProgress> progress = [];

        await installer.InstallAsync(new SyncProgress(progress.Add), CancellationToken.None);

        LlamaServerFiles files = installer.InstalledFiles()!;
        Assert.Equal("llama-server.exe", Path.GetFileName(files.Server));
        Assert.True(File.Exists(files.Server));
        Assert.True(File.Exists(Path.Combine(Path.GetDirectoryName(files.Server)!, "cudart64_12.dll")));
        Assert.Equal("model", await File.ReadAllTextAsync(files.Model));
        Assert.Equal("eyes", await File.ReadAllTextAsync(files.Projector));
        Assert.Equal("draft", await File.ReadAllTextAsync(files.Draft!));
        Assert.Equal(installer.TotalBytes, progress[^1].BytesDone);
        Assert.Equal(installer.TotalBytes, progress[^1].BytesTotal);
        Assert.False(Directory.Exists(Path.Combine(_folder.Combine("ai"), "downloads")), "The archives are thrown away once unpacked.");
    }

    [Fact]
    public async Task Remove_TakesEverythingAway()
    {
        BuiltInAiInstaller installer = Installer();
        await installer.InstallAsync(null, CancellationToken.None);

        installer.Remove();

        Assert.Null(installer.InstalledFiles());
        Assert.False(Directory.Exists(_folder.Combine("ai")));
    }

    [Theory]
    [InlineData(GpuVendor.Nvidia, "cuda")]
    [InlineData(GpuVendor.Amd, "vulkan")]
    [InlineData(GpuVendor.Intel, "vulkan")]
    public void TheServer_FitsTheGraphicsCard(GpuVendor vendor, string build)
    {
        IReadOnlyList<DownloadFile> files = BuiltInDownloads.ServerFor(vendor, onWindows: true);

        Assert.All(files, file => Assert.Contains(build, file.Name, StringComparison.Ordinal));
        Assert.All(files, file => Assert.Contains(BuiltInDownloads.LlamaBuild, file.Url.ToString(), StringComparison.Ordinal));
        Assert.Empty(BuiltInDownloads.ServerFor(vendor, onWindows: false));
    }

    [Fact]
    public void TheModel_IsGemma12B_WithItsEyes()
    {
        Assert.Equal(
            ["gemma-4-12B-it-Q4_0.gguf", "mmproj-gemma-4-12B-it-BF16.gguf", "mtp-gemma-4-12B-it-Q4_0.gguf"],
            BuiltInDownloads.Model.Select(file => file.Name));
        Assert.All(BuiltInDownloads.Model, file => Assert.Equal(64, file.Sha256.Length));
    }

    private BuiltInAiInstaller Installer()
    {
        DownloadFile server = Serve("llama-b1-bin-win-cuda-x64.zip", Zip(("llama-server.exe", "server"), ("ggml.dll", "lib")));
        DownloadFile runtime = Serve("cudart-llama-bin-win-cuda-x64.zip", Zip(("cudart64_12.dll", "runtime")));
        DownloadFile model = Serve("model.gguf", "model"u8.ToArray());
        DownloadFile projector = Serve("mmproj.gguf", "eyes"u8.ToArray());
        DownloadFile draft = Serve("mtp.gguf", "draft"u8.ToArray());
        return new BuiltInAiInstaller(new FileDownloader(new HttpClient(new Server(_served))), _folder.Combine("ai"), [server, runtime], [model, projector, draft]);
    }

    private DownloadFile Serve(string name, byte[] content)
    {
        var url = new Uri($"https://example.org/{name}");
        _served[url.ToString()] = content;
        return new DownloadFile(name, url, content.Length, Convert.ToHexStringLower(SHA256.HashData(content)));
    }

    private static byte[] Zip(params (string Name, string Content)[] entries)
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach ((string name, string content) in entries)
            {
                using var writer = new StreamWriter(archive.CreateEntry(name).Open());
                writer.Write(content);
            }
        }

        return stream.ToArray();
    }

    private sealed class SyncProgress(Action<BuiltInAiProgress> report) : IProgress<BuiltInAiProgress>
    {
        public void Report(BuiltInAiProgress value)
        {
            report(value);
        }
    }

    private sealed class Server(Dictionary<string, byte[]> files) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            byte[] content = files[request.RequestUri!.ToString()];
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(content) });
        }
    }
}
