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

    /// <summary>SHA-256 of the whole file, read in blocks so that cancelling a 440 MB mesh takes effect at once.</summary>
    public static string ComputeFullHash(string path, CancellationToken cancellationToken = default)
    {
        using FileStream stream = LibraryFiles.OpenRead(path, bufferSize: 0);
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
}
