using System.Diagnostics;
using SprueGoblin.Core.Catalog;

namespace SprueGoblin.Core.Scanning;

/// <param name="FilesDone">Files looked at so far, including those the catalog already knew.</param>
public sealed record ScanProgress(int FilesDone, int FilesTotal);

/// <summary>What a scan found.</summary>
/// <param name="FilesRead">Files that were new or changed and had to be read; 0 on a rescan of an unchanged library.</param>
/// <param name="UnreadableFiles">Files that could not be opened, e.g. locked or without permission; they are left out.</param>
/// <param name="DuplicateGroups">Sets of identical meshes, across the whole catalog.</param>
public sealed record ScanReport(
    int Kits,
    int Meshes,
    int Pictures,
    int Attachments,
    int JunkFiles,
    int FilesRead,
    int UnreadableFiles,
    int DuplicateGroups,
    TimeSpan Elapsed);

/// <summary>
/// Scans a library into the catalog. Files whose size and modification time are unchanged since the last scan
/// are taken from the catalog, so a rescan only reads what is new. The catalog changes in one step at the end:
/// a cancelled scan leaves it as it was. Only reads the library, never writes to it.
/// </summary>
public sealed class LibraryScanner(CatalogDatabase catalog, TimeProvider? timeProvider = null)
{
    private const int ProgressInterval = 25;

    private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;

    public Task<ScanReport> ScanAsync(string root, IProgress<ScanProgress>? progress, CancellationToken cancellationToken)
    {
        return Task.Run(() => Scan(root, progress, cancellationToken), cancellationToken);
    }

    private ScanReport Scan(string root, IProgress<ScanProgress>? progress, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var stopwatch = Stopwatch.StartNew();
        LibraryContents contents = LibraryLayout.Read(root);
        var reader = new FileReader(root, catalog.GetKnownFiles(root), contents, progress, cancellationToken);

        List<Kit> kits = [];
        foreach (KitLocation location in contents.KitFolders)
        {
            kits.Add(KitAnalyzer.Analyze(root, location, reader.Read(location.Files)));
        }

        IReadOnlyList<LibraryFile> looseFiles = reader.Read(contents.LooseFiles);
        foreach (KitLocation location in LibraryLayout.LooseKits(looseFiles))
        {
            LibraryFile[] files = [.. location.Files.Select(path => looseFiles.First(file => file.RelativePath == path))];
            kits.Add(KitAnalyzer.Analyze(root, location, files));
        }

        cancellationToken.ThrowIfCancellationRequested();
        catalog.SaveScan(root, kits, _time.GetUtcNow());
        int duplicateGroups = ConfirmDuplicates(cancellationToken);

        KitFile[] kitFiles = [.. kits.SelectMany(kit => kit.Files)];
        return new ScanReport(
            Kits: kits.Count,
            Meshes: kitFiles.Count(file => file.File.Kind.IsMesh()),
            Pictures: kitFiles.Count(file => file.File.Kind == FileKind.Image),
            Attachments: kitFiles.Count(file => file.File.Kind == FileKind.Attachment),
            JunkFiles: reader.JunkFiles,
            FilesRead: reader.FilesRead,
            UnreadableFiles: reader.UnreadableFiles,
            DuplicateGroups: duplicateGroups,
            Elapsed: stopwatch.Elapsed);
    }

    /// <summary>
    /// Computes the full hash of every mesh whose fingerprint another mesh shares. Each hash is saved as soon as
    /// it is known, so a cancelled run does not have to start over.
    /// </summary>
    private int ConfirmDuplicates(CancellationToken cancellationToken)
    {
        foreach ((long fileId, string path) in catalog.GetFilesNeedingFullHash())
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                catalog.SetFullHash(fileId, FileFingerprint.ComputeFullHash(path));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Without a full hash the file simply isn't reported as a duplicate.
            }
        }

        return catalog.GetDuplicateGroups().Count;
    }

    /// <summary>Classifies and fingerprints files, or takes them from the catalog when unchanged; counts as it goes.</summary>
    private sealed class FileReader(
        string root,
        IReadOnlyDictionary<string, LibraryFile> knownFiles,
        LibraryContents contents,
        IProgress<ScanProgress>? progress,
        CancellationToken cancellationToken)
    {
        private readonly int _filesTotal = contents.KitFolders.Sum(kit => kit.Files.Count) + contents.LooseFiles.Count;
        private int _filesDone;

        public int FilesRead { get; private set; }

        public int JunkFiles { get; private set; }

        public int UnreadableFiles { get; private set; }

        public IReadOnlyList<LibraryFile> Read(IReadOnlyList<string> relativePaths)
        {
            List<LibraryFile> files = [];
            foreach (string relativePath in relativePaths)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (FileClassifier.IsJunk(relativePath))
                {
                    JunkFiles++;
                }
                else if (Describe(relativePath) is { } file)
                {
                    files.Add(file);
                }

                ReportProgress();
            }

            return files;
        }

        private LibraryFile? Describe(string relativePath)
        {
            string path = Path.Combine(root, relativePath);
            try
            {
                var info = new FileInfo(path);
                long size = info.Length;
                DateTime modified = info.LastWriteTimeUtc;
                bool isUnchanged = knownFiles.TryGetValue(relativePath, out LibraryFile? known)
                    && known.Size == size
                    && known.ModifiedUtc == modified;
                if (isUnchanged)
                {
                    return known;
                }

                FileClassification classification = FileClassifier.Classify(path);
                FilesRead++;
                return new LibraryFile(relativePath, size, modified, classification.Kind, classification.TriangleCount, FileFingerprint.Compute(path));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                UnreadableFiles++;
                return null;
            }
        }

        private void ReportProgress()
        {
            _filesDone++;
            if (_filesDone % ProgressInterval == 0 || _filesDone == _filesTotal)
            {
                progress?.Report(new ScanProgress(_filesDone, _filesTotal));
            }
        }
    }
}
