using System.Text;
using SprueGoblin.Core.Scanning;

namespace SprueGoblin.Tests.Scanning;

/// <summary>A small model library in a temporary folder, built file by file for one test.</summary>
internal sealed class TestLibrary : IDisposable
{
    private readonly TemporaryFolder _folder = new();
    private readonly List<string> _denied = [];

    public TestLibrary()
    {
        Root = _folder.Combine("library");
        Directory.CreateDirectory(Root);
    }

    public string Root { get; }

    /// <summary>Adds a binary STL with one triangle.</summary>
    public TestLibrary Mesh(string relativePath)
    {
        return Add(relativePath, TestFiles.BinaryStl(triangles: 1));
    }

    public TestLibrary Png(string relativePath)
    {
        return Add(relativePath, TestFiles.Png());
    }

    public TestLibrary Text(string relativePath, string text)
    {
        return Add(relativePath, Encoding.UTF8.GetBytes(text));
    }

    public TestLibrary Folder(string relativePath)
    {
        Directory.CreateDirectory(FullPath(relativePath));
        return this;
    }

    public TestLibrary Add(string relativePath, byte[] content)
    {
        string path = FullPath(relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, content);
        return this;
    }

    public string FullPath(string relativePath)
    {
        return Path.Combine(Root, relativePath.Replace('/', Path.DirectorySeparatorChar));
    }

    /// <summary>The files of a kit as the scanner would hand them to the analyzer.</summary>
    public IReadOnlyList<LibraryFile> FilesOf(KitLocation kit)
    {
        return [.. kit.Files.Select(Describe)];
    }

    public LibraryFile Describe(string relativePath)
    {
        string path = FullPath(relativePath);
        var info = new FileInfo(path);
        FileClassification classification = FileClassifier.Classify(path);
        return new LibraryFile(relativePath, info.Length, info.LastWriteTimeUtc, classification.Kind, classification.TriangleCount, Fingerprint: "");
    }

    /// <summary>
    /// Takes away the right to list or read a folder, as macOS privacy settings or a root-owned extract do.
    /// Given back on dispose, so the temporary folder can be deleted.
    /// </summary>
    public TestLibrary DenyAccess(string relativePath)
    {
        string path = FullPath(relativePath);
        if (OperatingSystem.IsWindows())
        {
            RunIcacls($"\"{path}\" /deny *S-1-1-0:(OI)(CI)(RX)");
        }
        else
        {
            File.SetUnixFileMode(path, UnixFileMode.None);
        }

        _denied.Add(path);
        return this;
    }

    public void Dispose()
    {
        foreach (string path in _denied)
        {
            if (OperatingSystem.IsWindows())
            {
                RunIcacls($"\"{path}\" /remove:d *S-1-1-0");
            }
            else
            {
                File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
        }

        _folder.Dispose();
    }

    private static void RunIcacls(string arguments)
    {
        using System.Diagnostics.Process process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("icacls", arguments)
        {
            RedirectStandardOutput = true,
            UseShellExecute = false,
        })!;
        process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
    }
}
