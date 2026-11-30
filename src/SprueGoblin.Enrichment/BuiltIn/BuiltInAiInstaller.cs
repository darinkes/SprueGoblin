using System.IO.Compression;
using SprueGoblin.Core.Platform;

namespace SprueGoblin.Enrichment.BuiltIn;

/// <summary>
/// What the built-in AI downloads, pinned to versions measured on a gaming card (RTX 2080 Ti, 11 GB). A pinned
/// llama.cpp build, not "latest": the release marked latest held no programs at all when this was written.
/// </summary>
public static class BuiltInDownloads
{
    public const string LlamaBuild = "b12868";

    /// <summary>Stored with each answer as the model's name.</summary>
    public const string ModelName = "gemma-4-12B-it-Q4_0";

    private const string LlamaReleases = $"https://github.com/ggml-org/llama.cpp/releases/download/{LlamaBuild}/";
    private const string GemmaFiles = "https://huggingface.co/ggml-org/gemma-4-12B-it-GGUF/resolve/main/";

    /// <summary>
    /// The model, its vision part and its draft heads: 7.6 GB together, Apache 2.0, from llama.cpp's own repository.
    /// </summary>
    public static IReadOnlyList<DownloadFile> Model { get; } =
    [
        new("gemma-4-12B-it-Q4_0.gguf", new Uri(GemmaFiles + "gemma-4-12B-it-Q4_0.gguf"), 7_219_673_216,
            "3712b9bd32cae83a22f67ee7a4466d8d7a4f21646ac8a07d19bf9418e8767a70"),
        new("mmproj-gemma-4-12B-it-BF16.gguf", new Uri(GemmaFiles + "mmproj-gemma-4-12B-it-BF16.gguf"), 175_115_648,
            "b9d4500e269ea3ad8a83b1fc55f553ed8c6b9ed35309b86c2fe9c4d8b47f9440"),
        new("mtp-gemma-4-12B-it-Q4_0.gguf", new Uri(GemmaFiles + "mtp-gemma-4-12B-it-Q4_0.gguf"), 253_708_960,
            "b894e614824dfc2746b26d3c3ba78c50000a464382682502392b4325257b7602"),
    ];

    /// <summary>
    /// The server for the graphics card: CUDA for NVIDIA (with its runtime), Vulkan for the others. Only Windows
    /// builds are pinned so far; Linux and macOS use Ollama until someone measures there.
    /// </summary>
    public static IReadOnlyList<DownloadFile> ServerFor(GpuVendor vendor, bool onWindows)
    {
        if (!onWindows)
        {
            return [];
        }

        return vendor == GpuVendor.Nvidia
            ? [
                new($"llama-{LlamaBuild}-bin-win-cuda-12.4-x64.zip", new Uri(LlamaReleases + $"llama-{LlamaBuild}-bin-win-cuda-12.4-x64.zip"), 371_684_518,
                    "e4723b55eedf8bae4bc0d87904f3ad2246ce88b1e43866d5c55e8f98ec516767"),
                new("cudart-llama-bin-win-cuda-12.4-x64.zip", new Uri(LlamaReleases + "cudart-llama-bin-win-cuda-12.4-x64.zip"), 391_443_627,
                    "8c79a9b226de4b3cacfd1f83d24f962d0773be79f1e7b75c6af4ded7e32ae1d6"),
            ]
            : [
                new($"llama-{LlamaBuild}-bin-win-vulkan-x64.zip", new Uri(LlamaReleases + $"llama-{LlamaBuild}-bin-win-vulkan-x64.zip"), 39_467_608,
                    "1f752e73e83deb161133ab79538883525cfc18d8c84a37c4fb61f072ced213e0"),
            ];
    }
}

/// <param name="File">The file being downloaded or unpacked; null at the end.</param>
public sealed record BuiltInAiProgress(long BytesDone, long BytesTotal, string? File);

/// <summary>
/// Puts the built-in AI into SprueGoblin's own data folder: the server's archives are unpacked into one folder, the
/// model files lie beside it. Nothing is installed in the system, and <see cref="Remove"/> takes it all away.
/// </summary>
public sealed class BuiltInAiInstaller(FileDownloader downloader, string directory, IReadOnlyList<DownloadFile> serverFiles, IReadOnlyList<DownloadFile> modelFiles)
{
    private string ServerDirectory => Path.Combine(directory, "server");

    private string ModelDirectory => Path.Combine(directory, "model");

    private string DownloadDirectory => Path.Combine(directory, "downloads");

    public long TotalBytes => serverFiles.Concat(modelFiles).Sum(file => file.Size);

    /// <summary>The files the server needs once all are in place; null before.</summary>
    public LlamaServerFiles? InstalledFiles()
    {
        string? server = FindServer();
        string[] models = [.. modelFiles.Select(file => Path.Combine(ModelDirectory, file.Name))];
        if (server is null || models.Length < 2 || !models.All(File.Exists))
        {
            return null;
        }

        return new LlamaServerFiles(server, models[0], models[1], models.Length > 2 ? models[2] : null);
    }

    /// <summary>
    /// Downloads what is missing, also after a break, and unpacks the server. The archives are deleted once
    /// unpacked; the model, 7 GB, is downloaded straight to its place.
    /// </summary>
    public async Task InstallAsync(IProgress<BuiltInAiProgress>? progress, CancellationToken cancellationToken)
    {
        long done = 0;
        long total = TotalBytes;
        foreach (DownloadFile file in serverFiles)
        {
            string archive = Path.Combine(DownloadDirectory, file.Name);
            if (FindServer() is null || !File.Exists(archive))
            {
                long before = done;
                await downloader.DownloadAsync(file, archive, Report(before, file.Name), cancellationToken);
            }

            done += file.Size;
        }

        if (FindServer() is null)
        {
            Unpack();
        }

        foreach (DownloadFile file in modelFiles)
        {
            long before = done;
            await downloader.DownloadAsync(file, Path.Combine(ModelDirectory, file.Name), Report(before, file.Name), cancellationToken);
            done += file.Size;
        }

        progress?.Report(new BuiltInAiProgress(total, total, null));

        IProgress<long> Report(long before, string name)
        {
            return new FileProgress(progress, before, total, name);
        }
    }

    /// <summary>
    /// One file's bytes as part of the whole, passed on at once: a Progress&lt;T&gt; here would post them later, after
    /// the final report. The caller's progress takes them to the UI thread.
    /// </summary>
    private sealed class FileProgress(IProgress<BuiltInAiProgress>? progress, long before, long total, string name) : IProgress<long>
    {
        public void Report(long value)
        {
            progress?.Report(new BuiltInAiProgress(before + value, total, name));
        }
    }

    /// <summary>Takes the built-in AI away again, 8 GB; the server must not run meanwhile.</summary>
    public void Remove()
    {
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    /// <summary>All archives into one folder (the CUDA runtime belongs next to the server), then the archives go.</summary>
    private void Unpack()
    {
        string unpacking = ServerDirectory + ".new";
        if (Directory.Exists(unpacking))
        {
            Directory.Delete(unpacking, recursive: true);
        }

        foreach (DownloadFile file in serverFiles)
        {
            ZipFile.ExtractToDirectory(Path.Combine(DownloadDirectory, file.Name), unpacking, overwriteFiles: true);
        }

        if (Directory.Exists(ServerDirectory))
        {
            Directory.Delete(ServerDirectory, recursive: true);
        }

        Directory.Move(unpacking, ServerDirectory);
        Directory.Delete(DownloadDirectory, recursive: true);
    }

    private string? FindServer()
    {
        if (!Directory.Exists(ServerDirectory))
        {
            return null;
        }

        string name = OperatingSystem.IsWindows() ? "llama-server.exe" : "llama-server";
        return Directory.EnumerateFiles(ServerDirectory, name, SearchOption.AllDirectories).FirstOrDefault();
    }
}
