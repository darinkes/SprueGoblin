using System.Text;
using SprueGoblin.Core.Scanning;

namespace SprueGoblin.Tests.Scanning;

/// <summary>A small model library in a temporary folder, built file by file for one test.</summary>
internal sealed class TestLibrary : IDisposable
{
    private readonly TemporaryFolder _folder = new();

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

    public void Dispose()
    {
        _folder.Dispose();
    }
}
