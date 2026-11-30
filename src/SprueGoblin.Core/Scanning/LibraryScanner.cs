using System.Diagnostics;
using SprueGoblin.Core.Catalog;

namespace SprueGoblin.Core.Scanning;

/// <summary>What a scan is doing; after reading, saving and checking duplicates took 8 s of a first 10 s scan.</summary>
public enum ScanPhase
{
    Reading,
    Saving,

    /// <summary>Reading meshes that share a fingerprint in full; the counts are those meshes.</summary>
    CheckingDuplicates,
}

/// <param name="FilesDone">Files looked at so far, including those the catalog already knew.</param>
/// <param name="CurrentPath">The file just read, relative to the scanned folder with "/"; null when not known.</param>
public sealed record ScanProgress(int FilesDone, int FilesTotal, string? CurrentPath = null, ScanPhase Phase = ScanPhase.Reading);

/// <summary>What a scan found.</summary>
/// <param name="FilesRead">Files that were new or changed and had to be read; 0 on a rescan of an unchanged library.</param>
/// <param name="UnreadableFiles">
/// Files that could not be opened, e.g. locked or without permission. What the catalog knew about them is kept.
/// </param>
/// <param name="UnreadableFolders">Folders that could not be listed; what the catalog knew below them is kept.</param>
/// <param name="OfflineFiles">
/// Cloud placeholders (OneDrive, Dropbox) that reading would download; they are left alone.
/// </param>
/// <param name="LibraryLooksEmpty">
/// True when the library had kits before and now shows none, as an unmounted drive's empty mount point does. The
/// catalog is then left as it was; forgetting the library is the user's decision.
/// </param>
/// <param name="DuplicateGroups">Sets of identical meshes, across the whole catalog.</param>
public sealed record ScanReport(
    int Kits,
    int Meshes,
    int Pictures,
    int Attachments,
    int JunkFiles,
    int FilesRead,
    int UnreadableFiles,
    int UnreadableFolders,
    int OfflineFiles,
    bool LibraryLooksEmpty,
    int DuplicateGroups,
    TimeSpan Elapsed);

/// <summary>
/// Scans a library into the catalog. Files whose size and modification time are unchanged since the last scan
/// are taken from the catalog, so a rescan only reads what is new. The catalog changes in one step at the end:
/// a cancelled scan leaves it as it was. Whatever could not be looked at keeps its catalog entry, so a folder
/// without permission or a locked file is never mistaken for a deleted one. Only reads the library, never
/// writes to it.
/// </summary>
public sealed class LibraryScanner(CatalogDatabase catalog, TimeProvider? timeProvider = null)
{
    private const int ProgressInterval = 25;

    private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;

    public Task<ScanReport> ScanAsync(string root, IProgress<ScanProgress>? progress, CancellationToken cancellationToken)
    {
        return ScanAsync(new ScanRoot(root), progress, cancellationToken);
    }

    /// <summary>Scans a library, or the kits, collections and files the user chose in one folder.</summary>
    public Task<ScanReport> ScanAsync(ScanRoot root, IProgress<ScanProgress>? progress, CancellationToken cancellationToken)
    {
        return Task.Run(() => Scan(root, progress, cancellationToken), cancellationToken);
    }

    private ScanReport Scan(ScanRoot scanRoot, IProgress<ScanProgress>? progress, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var stopwatch = Stopwatch.StartNew();
        string root = scanRoot.Directory;
        LibraryContents contents = LibraryLayout.Read(scanRoot);
        IReadOnlyDictionary<string, LibraryFile> knownFiles = catalog.GetKnownFiles(root);
        var reader = new FileReader(root, knownFiles, contents, progress, cancellationToken);

        List<Kit> kits = [];
        foreach (KitLocation location in contents.KitFolders)
        {
            kits.Add(KitAnalyzer.Analyze(root, location, reader.Read(location.Files)));
        }

        IReadOnlyList<LibraryFile> looseFiles = reader.Read(contents.LooseFiles);
        var looseFilesByPath = looseFiles.ToDictionary(file => file.RelativePath, StringComparer.Ordinal);
        foreach (KitLocation location in LibraryLayout.LooseKits(looseFiles))
        {
            LibraryFile[] files = [.. location.Files.Select(path => looseFilesByPath[path])];
            kits.Add(KitAnalyzer.Analyze(root, location, files));
        }

        cancellationToken.ThrowIfCancellationRequested();
        bool looksEmpty = kits.Count == 0 && knownFiles.Count > 0;
        if (!looksEmpty)
        {
            progress?.Report(new ScanProgress(0, 0, Phase: ScanPhase.Saving));
            catalog.SaveScan(root, kits, _time.GetUtcNow(), contents.UnreadableFolders);
        }

        int duplicateGroups = ConfirmDuplicates(progress, cancellationToken);

        KitFile[] kitFiles = [.. kits.SelectMany(kit => kit.Files)];
        return new ScanReport(
            Kits: kits.Count,
            Meshes: kitFiles.Count(file => file.File.Kind.IsMesh()),
            Pictures: kitFiles.Count(file => file.File.Kind == FileKind.Image),
            Attachments: kitFiles.Count(file => file.File.Kind == FileKind.Attachment),
            JunkFiles: contents.JunkFiles + reader.JunkFiles,
            FilesRead: reader.FilesRead,
            UnreadableFiles: reader.UnreadableFiles,
            UnreadableFolders: contents.UnreadableFolders.Count,
            OfflineFiles: reader.OfflineFiles,
            LibraryLooksEmpty: looksEmpty,
            DuplicateGroups: duplicateGroups,
            Elapsed: stopwatch.Elapsed);
    }

    /// <summary>
    /// Computes the full hash of every mesh whose fingerprint another mesh shares. Each hash is saved as soon as
    /// it is known, so a cancelled run does not have to start over.
    /// </summary>
    private int ConfirmDuplicates(IProgress<ScanProgress>? progress, CancellationToken cancellationToken)
    {
        IReadOnlyList<(long FileId, string Path)> files = catalog.GetFilesNeedingFullHash();
        for (int index = 0; index < files.Count; index++)
        {
            (long fileId, string path) = files[index];
            progress?.Report(new ScanProgress(index, files.Count, Phase: ScanPhase.CheckingDuplicates));
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                catalog.SetFullHash(fileId, FileFingerprint.ComputeFullHash(path, cancellationToken));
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

        public int OfflineFiles { get; private set; }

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

                ReportProgress(relativePath);
            }

            return files;
        }

        /// <summary>
        /// Describes a file, from the catalog when it is unchanged. A file that can't be read keeps what the
        /// catalog knew (null for a new one), so a lock or a missing permission does not drop it.
        /// </summary>
        private LibraryFile? Describe(string relativePath)
        {
            string path = LibraryLayout.FullPath(root, relativePath);
            knownFiles.TryGetValue(relativePath, out LibraryFile? known);
            try
            {
                var info = new FileInfo(path);
                long size = info.Length;
                DateTime modified = info.LastWriteTimeUtc;
                bool isUnchanged = known is not null && known.Size == size && known.ModifiedUtc == modified;
                if (isUnchanged)
                {
                    return known;
                }

                if (IsCloudPlaceholder(info.Attributes))
                {
                    OfflineFiles++;
                    return known;
                }

                FileClassification classification = FileClassifier.Classify(path);
                FilesRead++;
                return new LibraryFile(relativePath, size, modified, classification.Kind, classification.TriangleCount, FileFingerprint.Compute(path));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                UnreadableFiles++;
                return known;
            }
        }

        /// <summary>
        /// A OneDrive or Dropbox file that is only in the cloud: even reading its first bytes would download all of
        /// it, and a library can hold 54 GB of those.
        /// </summary>
        private static bool IsCloudPlaceholder(FileAttributes attributes)
        {
            const FileAttributes RecallOnOpen = (FileAttributes)0x00040000;
            const FileAttributes RecallOnDataAccess = (FileAttributes)0x00400000;
            return (attributes & (FileAttributes.Offline | RecallOnOpen | RecallOnDataAccess)) != 0;
        }

        private void ReportProgress(string relativePath)
        {
            _filesDone++;
            if (_filesDone % ProgressInterval == 0 || _filesDone == _filesTotal)
            {
                progress?.Report(new ScanProgress(_filesDone, _filesTotal, relativePath));
            }
        }
    }
}
