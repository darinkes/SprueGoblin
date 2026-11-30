namespace SprueGoblin.Core.Scanning;

/// <summary>The one way SprueGoblin opens files in a model library.</summary>
public static class LibraryFiles
{
    /// <summary>
    /// Opens a library file for reading only, sharing it fully: a slicer saving to it or a tool deleting it must
    /// not fail because SprueGoblin happens to be looking at it.
    /// </summary>
    public static FileStream OpenRead(string path, int bufferSize = 4096, FileOptions options = FileOptions.None)
    {
        return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, bufferSize, options);
    }
}
