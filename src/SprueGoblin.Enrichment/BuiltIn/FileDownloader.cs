using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using SprueGoblin.Core.Enrichment;
using SprueGoblin.Enrichment.Resources;

namespace SprueGoblin.Enrichment.BuiltIn;

/// <summary>A file to download, with what it must be once it is there.</summary>
/// <param name="Name">The file's name on disk.</param>
/// <param name="Size">In bytes.</param>
/// <param name="Sha256">The SHA-256 of the content in hexadecimal; a file that doesn't match is thrown away.</param>
public sealed record DownloadFile(string Name, Uri Url, long Size, string Sha256);

/// <summary>
/// Downloads big files: a model is several gigabytes, so a download that broke off goes on where it stopped, and a
/// file is only put in place once its size and checksum are right.
/// </summary>
public sealed class FileDownloader(HttpClient http)
{
    private const int BufferSize = 1 << 20;

    /// <summary>The bytes of a download that are on disk while it runs, next to where the file will be.</summary>
    public static string PartPath(string targetPath)
    {
        return targetPath + ".part";
    }

    /// <param name="progress">How many bytes of the file are on disk, also from an earlier try.</param>
    /// <exception cref="EnrichmentException">The download failed or the file arrived damaged.</exception>
    public async Task DownloadAsync(DownloadFile file, string targetPath, IProgress<long>? progress, CancellationToken cancellationToken)
    {
        if (new FileInfo(targetPath) is { Exists: true } existing && existing.Length == file.Size)
        {
            progress?.Report(file.Size);
            return;
        }

        string partPath = PartPath(targetPath);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(targetPath))!);
        try
        {
            await ReceiveAsync(file, partPath, progress, cancellationToken);
        }
        catch (HttpRequestException e)
        {
            throw new EnrichmentException(Format(EnrichmentStrings.DownloadFailed, file.Name, e.Message), e);
        }
        catch (IOException e)
        {
            throw new EnrichmentException(Format(EnrichmentStrings.DownloadFailed, file.Name, e.Message), e);
        }

        long received = new FileInfo(partPath).Length;
        if (received != file.Size)
        {
            throw new EnrichmentException(Format(EnrichmentStrings.DownloadIncomplete, file.Name, received, file.Size));
        }

        if (!await HasHashAsync(partPath, file.Sha256, cancellationToken))
        {
            // A damaged file can't be mended by going on; the next try starts over.
            File.Delete(partPath);
            throw new EnrichmentException(Format(EnrichmentStrings.DownloadDamaged, file.Name));
        }

        File.Move(partPath, targetPath, overwrite: true);
    }

    /// <summary>Fills the part file: from where an earlier try stopped if the server allows, else from the start.</summary>
    private async Task ReceiveAsync(DownloadFile file, string partPath, IProgress<long>? progress, CancellationToken cancellationToken)
    {
        long onDisk = File.Exists(partPath) ? new FileInfo(partPath).Length : 0;
        if (onDisk > file.Size)
        {
            onDisk = 0;
        }

        if (onDisk == file.Size)
        {
            progress?.Report(onDisk);
            return;
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, file.Url);
        if (onDisk > 0)
        {
            request.Headers.Range = new RangeHeaderValue(onDisk, null);
        }

        using HttpResponseMessage response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException(Format(EnrichmentStrings.ServerAnswered, (int)response.StatusCode, response.ReasonPhrase ?? ""));
        }

        // A server that ignores the range sends the whole file again.
        bool goesOn = onDisk > 0 && response.StatusCode == HttpStatusCode.PartialContent;
        long written = goesOn ? onDisk : 0;
        await using var output = new FileStream(partPath, goesOn ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.None, BufferSize, useAsync: true);
        await using Stream input = await response.Content.ReadAsStreamAsync(cancellationToken);
        byte[] buffer = new byte[BufferSize];
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int read = await input.ReadAsync(buffer, cancellationToken);
            if (read == 0)
            {
                break;
            }

            await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
            written += read;
            progress?.Report(written);
        }
    }

    private static async Task<bool> HasHashAsync(string path, string expected, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, useAsync: true);
        byte[] hash = await SHA256.HashDataAsync(stream, cancellationToken);
        return string.Equals(Convert.ToHexStringLower(hash), expected, StringComparison.OrdinalIgnoreCase);
    }

    private static string Format(string format, params object[] values)
    {
        return string.Format(CultureInfo.CurrentCulture, format, values);
    }
}
