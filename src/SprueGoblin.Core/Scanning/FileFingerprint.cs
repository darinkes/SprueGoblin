using System.Globalization;
using System.Security.Cryptography;

namespace SprueGoblin.Core.Scanning;

/// <summary>
/// Cheap and full content hashes. The fingerprint (size plus a hash of the first and last 64 KB) recognises a
/// moved file and finds duplicate candidates without reading 54 GB; only candidates get the full hash.
/// </summary>
public static class FileFingerprint
{
    private const int EdgeLength = 64 * 1024;

    public static string Compute(string path)
    {
        using FileStream stream = LibraryFiles.OpenRead(path);
        long length = stream.Length;
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] buffer = new byte[EdgeLength];

        int read = stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
        hash.AppendData(buffer, 0, read);
        if (length > 2 * EdgeLength)
        {
            stream.Seek(-EdgeLength, SeekOrigin.End);
            read = stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
            hash.AppendData(buffer, 0, read);
        }
        else if (length > EdgeLength)
        {
            read = stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
            hash.AppendData(buffer, 0, read);
        }

        // Half of SHA-256 is plenty to tell files apart; the size in front keeps equal sizes together when sorted.
        string edges = Convert.ToHexStringLower(hash.GetHashAndReset().AsSpan(0, 16));
        return string.Create(CultureInfo.InvariantCulture, $"{length:x}-{edges}");
    }

    /// <summary>
    /// The same fingerprint from a stream read front to back, as a file inside an archive is: the first 64 KB, then
    /// the last 64 KB (or what follows the first 64 KB when there is less), kept while the rest streams past.
    /// </summary>
    public static string Compute(Stream stream, long length)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] buffer = new byte[EdgeLength];
        int read = stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
        hash.AppendData(buffer, 0, read);

        if (length > EdgeLength)
        {
            int tailLength = (int)Math.Min(EdgeLength, length - EdgeLength);
            byte[] tail = ReadTail(stream, tailLength);
            hash.AppendData(tail);
        }

        string edges = Convert.ToHexStringLower(hash.GetHashAndReset().AsSpan(0, 16));
        return string.Create(CultureInfo.InvariantCulture, $"{length:x}-{edges}");
    }

    /// <summary>SHA-256 of the whole file, read in blocks so that cancelling a 440 MB mesh takes effect at once.</summary>
    public static string ComputeFullHash(string path, CancellationToken cancellationToken = default)
    {
        using Stream stream = LibraryFiles.OpenSequential(path);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] buffer = new byte[1024 * 1024];
        int read;
        do
        {
            cancellationToken.ThrowIfCancellationRequested();
            read = stream.Read(buffer);
            hash.AppendData(buffer, 0, read);
        }
        while (read > 0);

        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    /// <summary>The last <paramref name="length"/> bytes of what is left in the stream, in a ring buffer.</summary>
    private static byte[] ReadTail(Stream stream, int length)
    {
        byte[] ring = new byte[length];
        byte[] chunk = new byte[1024 * 1024];
        long total = 0;
        int read;
        while ((read = stream.Read(chunk)) > 0)
        {
            for (int offset = 0; offset < read;)
            {
                int position = (int)(total % length);
                int count = Math.Min(read - offset, length - position);
                Array.Copy(chunk, offset, ring, position, count);
                offset += count;
                total += count;
            }
        }

        if (total < length)
        {
            return ring[..(int)total];
        }

        // Unroll the ring so the oldest byte comes first, as in the file.
        int start = (int)(total % length);
        return [.. ring[start..], .. ring[..start]];
    }
}
