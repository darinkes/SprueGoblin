using System.Diagnostics;
using System.Xml;
using SprueGoblin.Core.Catalog;

namespace SprueGoblin.Meshes;

/// <param name="Done">Meshes handled so far in this run, rendered or failed.</param>
/// <param name="Total">Meshes this run has to handle.</param>
public sealed record PreviewProgress(int Done, int Total);

/// <param name="Rendered">Meshes measured, with pictures unless they had no triangles.</param>
/// <param name="Failed">Meshes that could not be read; they are recorded and not tried again.</param>
public sealed record PreviewRunReport(int Rendered, int Failed, long Triangles, TimeSpan Elapsed);

/// <summary>
/// Renders the previews the catalog's meshes are missing, a few at a time. Each finished mesh is saved at once,
/// so a cancelled run resumes where it stopped. A mesh that can't be read gets its error recorded and is not
/// tried again until the renderer changes.
/// </summary>
public sealed class PreviewWorker(
    CatalogDatabase catalog,
    PreviewStore store,
    int mainSize = 512,
    int sheetCellSize = 384,
    int? parallelism = null)
{
    private const int ProgressInterval = 10;

    // What one render may hold at its peak: about 55 MB of canvases, the outlines of one view and, for a big OBJ,
    // its list of vertices.
    private const long MemoryPerRender = 150L * 1024 * 1024;

    private readonly int _parallelism = parallelism ?? DefaultParallelism(Environment.ProcessorCount, GC.GetGCMemoryInfo().TotalAvailableMemoryBytes);

    /// <summary>
    /// One render per processor thread but one, for the app itself, and no more than fit into a quarter of the
    /// memory. Rendering is arithmetic, not disk: on a 24-thread CPU with an NVMe disk the whole library took
    /// 5:05 with 4 at a time, 2:00 with 16 and 1:40 with 24.
    /// </summary>
    public static int DefaultParallelism(int processorCount, long availableMemoryBytes)
    {
        long fitting = availableMemoryBytes / 4 / MemoryPerRender;
        return (int)Math.Max(1, Math.Min(processorCount - 1, fitting));
    }

    /// <param name="first">Fingerprints to render before the rest, such as the parts shown as kit covers.</param>
    /// <param name="rendered">Called on a worker thread with each fingerprint whose preview was just saved.</param>
    public async Task<PreviewRunReport> RunAsync(
        IProgress<PreviewProgress>? progress,
        CancellationToken cancellationToken,
        IReadOnlyCollection<string>? first = null,
        Action<string>? rendered = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var stopwatch = Stopwatch.StartNew();
        HashSet<string> firstSet = [.. first ?? []];
        // The biggest first, so the end of a run doesn't wait on one huge file while the other threads idle.
        PreviewCandidate[] pending = [.. catalog.GetPreviewCandidates()
            .Where(NeedsRendering)
            .OrderBy(candidate => firstSet.Contains(candidate.Fingerprint) ? 0 : 1)
            .ThenByDescending(candidate => candidate.Size)];
        if (pending.Length > 0)
        {
            progress?.Report(new PreviewProgress(0, pending.Length));
        }

        int done = 0;
        int renderedCount = 0;
        int failed = 0;
        long triangles = 0;

        var options = new ParallelOptions { MaxDegreeOfParallelism = _parallelism, CancellationToken = cancellationToken };
        await Parallel.ForEachAsync(pending, options, (candidate, token) =>
        {
            if (TryRender(candidate, token) is { } facts)
            {
                Interlocked.Increment(ref renderedCount);
                Interlocked.Add(ref triangles, facts.TriangleCount);
                rendered?.Invoke(candidate.Fingerprint);
            }
            else
            {
                Interlocked.Increment(ref failed);
            }

            int finished = Interlocked.Increment(ref done);
            // The first ones one by one: big meshes come first, and ten of them took half a minute.
            if (finished <= ProgressInterval || finished % ProgressInterval == 0 || finished == pending.Length)
            {
                progress?.Report(new PreviewProgress(finished, pending.Length));
            }

            return ValueTask.CompletedTask;
        });

        return new PreviewRunReport(renderedCount, failed, triangles, stopwatch.Elapsed);
    }

    /// <summary>
    /// Not yet tried with this renderer, or rendered but its pictures are gone (the thumbnail folder was cleared).
    /// A mesh without triangles has facts but no pictures.
    /// </summary>
    private bool NeedsRendering(PreviewCandidate candidate)
    {
        if (candidate.RendererVersion != PreviewStore.RendererVersion)
        {
            return true;
        }

        if (candidate.HasFailed)
        {
            return false;
        }

        bool isEmpty = catalog.GetMeshFacts(candidate.Fingerprint)?.TriangleCount == 0;
        return !isEmpty && !store.Has(candidate.Fingerprint);
    }

    /// <summary>Renders and saves one mesh; returns null after recording why it could not be read.</summary>
    private MeshFacts? TryRender(PreviewCandidate candidate, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        // With every core rendering, the window and whatever else runs on the computer still come first. The
        // thread belongs to the pool, so it gets its priority back afterwards.
        Thread thread = Thread.CurrentThread;
        ThreadPriority priority = thread.Priority;
        thread.Priority = ThreadPriority.BelowNormal;
        try
        {
            return Render(candidate, cancellationToken);
        }
        finally
        {
            thread.Priority = priority;
        }
    }

    private MeshFacts? Render(PreviewCandidate candidate, CancellationToken cancellationToken)
    {
        try
        {
            Preview preview = PreviewRenderer.Render(MeshFile.Open(candidate.Path, candidate.Kind), mainSize, sheetCellSize, cancellationToken);
            if (preview.Main is { } main && preview.Sheet is { } sheet)
            {
                store.Save(candidate.Fingerprint, ImageCodec.EncodeWebP(main), ImageCodec.EncodeWebP(sheet));
            }

            catalog.SaveMeshFacts(candidate.Fingerprint, preview.Facts, PreviewStore.RendererVersion);
            return preview.Facts;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or XmlException)
        {
            // A locked or vanished file is not the mesh's fault: leave it for the next run.
            if (e is not (FileNotFoundException or DirectoryNotFoundException or UnauthorizedAccessException) && !IsLocked(e))
            {
                catalog.SavePreviewError(candidate.Fingerprint, e.Message, PreviewStore.RendererVersion);
            }

            return null;
        }
    }

    private static bool IsLocked(Exception exception)
    {
        // Windows reports a sharing violation as an IOException with this HResult.
        const int SharingViolation = unchecked((int)0x80070020);
        return exception is IOException && exception.HResult == SharingViolation;
    }
}
