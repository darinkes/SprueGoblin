using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using SprueGoblin.Core.Enrichment;
using SprueGoblin.Enrichment.BuiltIn;

namespace SprueGoblin.Tests.Enrichment;

public sealed class FileDownloaderTests : IDisposable
{
    private static readonly byte[] s_content = [.. Enumerable.Range(0, 300_000).Select(index => (byte)(index * 7))];
    private static readonly DownloadFile s_file = new("model.gguf", new Uri("https://example.org/model.gguf"), s_content.Length, Hash(s_content));

    private readonly TemporaryFolder _folder = new();

    public void Dispose()
    {
        _folder.Dispose();
    }

    [Fact]
    public async Task Download_WritesTheFile_AndReportsProgress()
    {
        var server = new FileServer(s_content);
        string target = _folder.Combine("model.gguf");
        List<long> progress = [];

        await new FileDownloader(new HttpClient(server)).DownloadAsync(s_file, target, new SyncProgress(progress.Add), CancellationToken.None);

        Assert.Equal(s_content, await File.ReadAllBytesAsync(target));
        Assert.False(File.Exists(target + ".part"));
        Assert.Equal(s_content.Length, progress[^1]);
    }

    [Fact]
    public async Task ABrokenOffDownload_GoesOnWhereItStopped()
    {
        string target = _folder.Combine("model.gguf");
        await File.WriteAllBytesAsync(target + ".part", s_content[..100_000]);
        var server = new FileServer(s_content);

        await new FileDownloader(new HttpClient(server)).DownloadAsync(s_file, target, null, CancellationToken.None);

        Assert.Equal("bytes=100000-", server.Ranges.Single());
        Assert.Equal(s_content, await File.ReadAllBytesAsync(target));
    }

    [Fact]
    public async Task AServerWithoutRanges_SendsItAllAgain()
    {
        string target = _folder.Combine("model.gguf");
        await File.WriteAllBytesAsync(target + ".part", s_content[..100_000]);

        await new FileDownloader(new HttpClient(new FileServer(s_content) { SupportsRanges = false })).DownloadAsync(s_file, target, null, CancellationToken.None);

        Assert.Equal(s_content, await File.ReadAllBytesAsync(target));
    }

    [Fact]
    public async Task ADamagedFile_IsThrownAway()
    {
        byte[] damaged = [.. s_content];
        damaged[5] ^= 0xFF;
        string target = _folder.Combine("model.gguf");

        EnrichmentException error = await Assert.ThrowsAsync<EnrichmentException>(
            () => new FileDownloader(new HttpClient(new FileServer(damaged))).DownloadAsync(s_file, target, null, CancellationToken.None));

        Assert.Contains("model.gguf", error.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(target));
        Assert.False(File.Exists(target + ".part"));
    }

    [Fact]
    public async Task AFileThatIsThere_IsNotDownloadedAgain()
    {
        string target = _folder.Combine("model.gguf");
        await File.WriteAllBytesAsync(target, s_content);
        var server = new FileServer(s_content);

        await new FileDownloader(new HttpClient(server)).DownloadAsync(s_file, target, null, CancellationToken.None);

        Assert.Equal(0, server.Requests);
    }

    [Fact]
    public async Task Cancelling_KeepsWhatArrived_ForTheNextTry()
    {
        string target = _folder.Combine("model.gguf");
        using var cancellation = new CancellationTokenSource();
        var server = new FileServer(s_content) { AfterBytes = (150_000, cancellation.Cancel) };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => new FileDownloader(new HttpClient(server)).DownloadAsync(s_file, target, null, cancellation.Token));

        // The chunk in flight when cancelled may be lost; what came before stays.
        Assert.True(new FileInfo(target + ".part").Length >= 100_000);
        Assert.False(File.Exists(target));
    }

    private static string Hash(byte[] content)
    {
        return Convert.ToHexStringLower(SHA256.HashData(content));
    }

    /// <summary>Progress that reports at once, on the calling thread.</summary>
    private sealed class SyncProgress(Action<long> report) : IProgress<long>
    {
        public void Report(long value)
        {
            report(value);
        }
    }

    /// <summary>Serves one file, from a byte range when asked and allowed.</summary>
    private sealed class FileServer(byte[] content) : HttpMessageHandler
    {
        public bool SupportsRanges { get; init; } = true;

        public (int Bytes, Action Then)? AfterBytes { get; init; }

        public List<string> Ranges { get; } = [];

        public int Requests { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests++;
            long from = 0;
            if (request.Headers.Range is { } range && SupportsRanges)
            {
                Ranges.Add(range.ToString());
                from = range.Ranges.Single().From ?? 0;
            }

            byte[] part = content[(int)from..];
            Stream body = AfterBytes is { } after ? new TrippingStream(part, after.Bytes - (int)from, after.Then) : new MemoryStream(part);
            var response = new HttpResponseMessage(from > 0 ? HttpStatusCode.PartialContent : HttpStatusCode.OK) { Content = new StreamContent(body) };
            response.Content.Headers.ContentLength = part.Length;
            if (from > 0)
            {
                response.Content.Headers.ContentRange = new ContentRangeHeaderValue(from, content.Length - 1, content.Length);
            }

            return Task.FromResult(response);
        }
    }

    /// <summary>Calls an action once so many bytes were read, e.g. to cancel a download half-way.</summary>
    private sealed class TrippingStream(byte[] content, int tripAt, Action trip) : MemoryStream(content)
    {
        private bool _tripped;

        public override int Read(byte[] buffer, int offset, int count)
        {
            return Trip(base.Read(buffer, offset, Math.Min(count, 10_000)));
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            return ValueTask.FromResult(Trip(base.Read(buffer.Span[..Math.Min(buffer.Length, 10_000)])));
        }

        private int Trip(int read)
        {
            if (!_tripped && Position >= tripAt)
            {
                _tripped = true;
                trip();
            }

            return read;
        }
    }
}
