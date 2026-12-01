using System.Diagnostics;
using System.Xml;
using SprueGoblin.Core.Catalog;

namespace SprueGoblin.Meshes;

/// <param name="Done">Meshes handled so far in this run, rendered or failed.</param>
/// <param name="Total">Meshes this run has to handle.</param>
/// <param name="WorkDone">The work of the meshes handled, in <see cref="PreviewWorker.WorkOf"/>'s units.</param>
/// <param name="WorkTotal">The work of all meshes this run has to handle.</param>
public sealed record PreviewProgress(int Done, int Total, long WorkDone = 0, long WorkTotal = 0)
{
    /// <summary>
    /// How far the run got, by work rather than by count: the biggest meshes come first, so the first tenth of
    /// the meshes can be half the time.
    /// </summary>
    public double Fraction
    {
        get
        {
            if (WorkTotal > 0)
            {
                return (double)WorkDone / WorkTotal;
            }

            return Total > 0 ? (double)Done / Total : 1;
        }
    }
}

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

    // Each mesh costs about 0.2 s whatever its size (canvases, outlines, encoding), as much as drawing 24 MB of
    // STL; measured on 126 meshes of the maintainer's library.
    private const long FixedWorkPerMesh = 24L * 1024 * 1024;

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

    /// <summary>A mesh's share of a run's time, for the estimate: its file size plus what any mesh costs.</summary>
    public static long WorkOf(PreviewCandidate candidate)
    {
        return candidate.Size + FixedWorkPerMesh;
    }

    /// <summary>
    /// The work done, with the meshes being rendered counted as half done: at the start every thread holds one of
    /// the biggest meshes, and leaving them out made the first estimates far too long.
    /// </summary>
    private static long WorkSoFar(ref long done, ref long started)
    {
        long finished = Interlocked.Read(ref done);
        return finished + ((Interlocked.Read(ref started) - finished) / 2);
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
        long workTotal = pending.Sum(WorkOf);
        if (pending.Length > 0)
        {
            progress?.Report(new PreviewProgress(0, pending.Length, 0, workTotal));
        }

        int done = 0;
        int renderedCount = 0;
        int failed = 0;
        long triangles = 0;
        long workDone = 0;
        long workStarted = 0;

        var options = new ParallelOptions { MaxDegreeOfParallelism = _parallelism, CancellationToken = cancellationToken };
        await Parallel.ForEachAsync(pending, options, (candidate, token) =>
        {
            Interlocked.Add(ref workStarted, WorkOf(candidate));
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

            Interlocked.Add(ref workDone, WorkOf(candidate));
            int finished = Interlocked.Increment(ref done);
            // The first ones one by one: big meshes come first, and ten of them took half a minute.
            if (finished <= ProgressInterval || finished % ProgressInterval == 0 || finished == pending.Length)
            {
                progress?.Report(new PreviewProgress(finished, pending.Length, WorkSoFar(ref workDone, ref workStarted), workTotal));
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
    /// <summary>
    /// Renders and saves one mesh now, outside a run: the kit page turns a part and shows it again at once. Null when
    /// the mesh could not be read; the reason is recorded as in a run.
    /// </summary>
    public MeshFacts? RenderOne(PreviewCandidate candidate, CancellationToken cancellationToken)
    {
        return TryRender(candidate, cancellationToken);
    }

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
            ITriangleSource mesh = TurnedMesh.Turn(MeshFile.Open(candidate.Path, candidate.Kind), candidate.QuarterTurns);
            Preview preview = PreviewRenderer.Render(mesh, mainSize, sheetCellSize, cancellationToken);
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
