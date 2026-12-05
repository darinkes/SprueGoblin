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
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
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
        private static readonly string[] s_entryExtensions = [".stl", ".obj", ".png", ".jpg", ".jpeg", ".gif", ".webp"];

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
                else if (Describe(relativePath, out FileState state) is { } file)
                {
                    files.Add(file);
                    if (file.Kind == FileKind.Attachment && LibraryArchives.IsArchiveName(relativePath))
                    {
                        files.AddRange(ArchiveEntries(file, state));
                    }
                }

                ReportProgress(relativePath);
            }

            return files;
        }

        /// <summary>
        /// Describes a file, from the catalog when it is unchanged. A file that can't be read keeps what the
        /// catalog knew (null for a new one), so a lock or a missing permission does not drop it.
        /// </summary>
        private LibraryFile? Describe(string relativePath, out FileState state)
        {
            string path = LibraryLayout.FullPath(root, relativePath);
            knownFiles.TryGetValue(relativePath, out LibraryFile? known);
            state = FileState.NotRead;
            try
            {
                var info = new FileInfo(path);
                long size = info.Length;
                DateTime modified = info.LastWriteTimeUtc;
                bool isUnchanged = known is not null && known.Size == size && known.ModifiedUtc == modified;
                if (isUnchanged)
                {
                    state = FileState.Unchanged;
                    return known;
                }

                if (IsCloudPlaceholder(info.Attributes))
                {
                    OfflineFiles++;
                    return known;
                }

                FileClassification classification = FileClassifier.Classify(path);
                FilesRead++;
                state = FileState.Read;
                return new LibraryFile(relativePath, size, modified, classification.Kind, classification.TriangleCount, FileFingerprint.Compute(path));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                UnreadableFiles++;
                return known;
            }
        }

        /// <summary>
        /// The entries of an archive: known ones while it is unchanged, offline or unreadable, else read anew. An
        /// unchanged archive without known entries is read too: catalogs from before ZIP support hold archives as
        /// plain attachments. An archive with no model in it is therefore listed again on every scan, which only
        /// reads its directory.
        /// </summary>
        private IEnumerable<LibraryFile> ArchiveEntries(LibraryFile archive, FileState state)
        {
            List<LibraryFile> known = [.. KnownEntries(archive.RelativePath)];
            bool mustRead = state == FileState.Read || (state == FileState.Unchanged && known.Count == 0);
            return mustRead ? ReadArchive(archive) : known;
        }

        /// <summary>
        /// The models and pictures inside a ZIP archive, as parts of the kit the archive lies in. Other entries
        /// (texts, slicer projects, archives in the archive) are left out. An archive that can't be read keeps what
        /// the catalog knew of it, like any other file.
        /// </summary>
        private List<LibraryFile> ReadArchive(LibraryFile archive)
        {
            string archivePath = LibraryLayout.FullPath(root, archive.RelativePath);
            try
            {
                List<LibraryFile> entries = [];
                foreach (ArchiveEntry entry in LibraryArchives.List(archivePath))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    string relativePath = LibraryArchives.EntryPath(archive.RelativePath, entry.Name);
                    if (FileClassifier.IsJunk(relativePath))
                    {
                        JunkFiles++;
                    }
                    else if (MayBeModelOrPicture(entry.Name) && DescribeEntry(archivePath, relativePath, entry, archive.ModifiedUtc) is { } file)
                    {
                        entries.Add(file);
                    }
                }

                return entries;
            }
            catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
            {
                UnreadableFiles++;
                return [.. KnownEntries(archive.RelativePath)];
            }
        }

        /// <summary>
        /// Classifies an entry from its first bytes, then streams it once for the fingerprint. Its time is the
        /// archive's, so the entry counts as unchanged exactly as long as the archive does.
        /// </summary>
        private LibraryFile? DescribeEntry(string archivePath, string relativePath, ArchiveEntry entry, DateTime archiveModified)
        {
            byte[] start = new byte[(int)Math.Min(FileClassifier.StartLength, entry.Length)];
            using (Stream stream = LibraryArchives.OpenEntry(archivePath, entry.Name))
            {
                stream.ReadAtLeast(start, start.Length, throwOnEndOfStream: false);
            }

            FileClassification classification = FileClassifier.ClassifyStart(start, entry.Length, entry.Name);
            if (!classification.Kind.IsMesh() && classification.Kind != FileKind.Image)
            {
                return null;
            }

            string fingerprint;
            using (Stream stream = LibraryArchives.OpenEntry(archivePath, entry.Name))
            {
                fingerprint = FileFingerprint.Compute(stream, entry.Length);
            }

            FilesRead++;
            return new LibraryFile(relativePath, entry.Length, archiveModified, classification.Kind, classification.TriangleCount, fingerprint);
        }

        /// <summary>What the catalog knew of an archive's entries, for an archive that is unchanged or can't be read.</summary>
        private IEnumerable<LibraryFile> KnownEntries(string archivePath)
        {
            string prefix = archivePath + LibraryArchives.Separator;
            return knownFiles.Values.Where(file => file.RelativePath.StartsWith(prefix, StringComparison.Ordinal));
        }

        /// <summary>How <see cref="Describe"/> came by a file's description.</summary>
        private enum FileState
        {
            /// <summary>Read just now.</summary>
            Read,

            /// <summary>Taken from the catalog: the file is as it was.</summary>
            Unchanged,

            /// <summary>Taken from the catalog, or left out if new: the file is offline or can't be read.</summary>
            NotRead,
        }

        /// <summary>
        /// Entries whose name says model or picture. Files lie about their kind, which the content then tells; but
        /// a name like "notes.txt" or "project.3mf" needn't be unpacked to be left out (a 3MF needs its whole archive).
        /// </summary>
        private static bool MayBeModelOrPicture(string entryName)
        {
            string extension = Path.GetExtension(entryName);
            return s_entryExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase);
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
