using SprueGoblin.Core.Catalog;
using SprueGoblin.Core.Scanning;
using SprueGoblin.Meshes;

namespace SprueGoblin.Tests;

/// <summary>
/// Checks against a real model library, run by hand: set SPRUEGOBLIN_LIBRARY to its folder, build, and run
/// <c>tests/SprueGoblin.Tests/bin/Debug/net10.0/SprueGoblin.Tests -class SprueGoblin.Tests.RealLibraryTests
/// -explicit only -showLiveOutput</c>. They only read the library. The numbers go to the test output for
/// comparing with the survey in AGENTS.md.
/// </summary>
public sealed class RealLibraryTests(ITestOutputHelper output)
{
    private static string? LibraryFolder => Environment.GetEnvironmentVariable("SPRUEGOBLIN_LIBRARY");

    /// <summary>
    /// Tells what each folder of the library is, as if dropped on its own: the library, each collection and each
    /// kit folder. Prints the ones that come out other than their place in the library says.
    /// </summary>
    [Fact(Explicit = true)]
    public void Detect_EveryFolder()
    {
        Assert.NotNull(LibraryFolder);
        output.WriteLine($"library: {LibrarySources.Detect(LibraryFolder)}");
        int collections = 0;
        int kits = 0;
        int kitsRight = 0;
        foreach (string collection in Directory.GetDirectories(LibraryFolder))
        {
            collections++;
            SourceShape collectionShape = LibrarySources.Detect(collection);
            if (collectionShape != SourceShape.Collection)
            {
                output.WriteLine($"collection {Path.GetFileName(collection)}: {collectionShape}");
            }

            foreach (string kit in Directory.GetDirectories(collection))
            {
                kits++;
                SourceShape kitShape = LibrarySources.Detect(kit);
                if (kitShape == SourceShape.Kit)
                {
                    kitsRight++;
                }
                else
                {
                    output.WriteLine($"kit {Path.GetFileName(collection)}/{Path.GetFileName(kit)}: {kitShape}");
                }
            }
        }

        output.WriteLine($"{collections} collections, {kitsRight} of {kits} kit folders seen as kits");
    }

    /// <summary>
    /// Renders about twenty parts (the largest mesh, OBJ, 3MF and ASCII STL files, and a spread of the rest) into
    /// SPRUEGOBLIN_RENDER_OUTPUT: each part's pictures and one gallery of all main views, to be looked at.
    /// </summary>
    [Fact(Explicit = true)]
    public void Render_Samples()
    {
        Assert.NotNull(LibraryFolder);
        string outputFolder = Environment.GetEnvironmentVariable("SPRUEGOBLIN_RENDER_OUTPUT") ?? Path.Combine(Path.GetTempPath(), "SprueGoblin.Renders");
        Directory.CreateDirectory(outputFolder);
        List<(string Path, FileKind Kind, long Size)> meshes = [];
        foreach (string path in Directory.EnumerateFiles(LibraryFolder, "*", SearchOption.AllDirectories))
        {
            string relativePath = LibraryLayout.RelativePath(LibraryFolder, path);
            FileKind kind = FileClassifier.IsJunk(relativePath) ? FileKind.Junk : FileClassifier.Classify(path).Kind;
            if (kind.IsMesh())
            {
                meshes.Add((path, kind, new FileInfo(path).Length));
            }
        }

        meshes.Sort((first, second) => string.CompareOrdinal(first.Path, second.Path));
        List<(string Path, FileKind Kind, long Size)> samples = [meshes.MaxBy(mesh => mesh.Size)];
        foreach (FileKind kind in new[] { FileKind.ThreeMf, FileKind.Obj, FileKind.AsciiStl })
        {
            samples.AddRange(meshes.Where(mesh => mesh.Kind == kind).Take(2));
        }

        int step = meshes.Count / (20 - samples.Count);
        samples.AddRange(meshes.Where((_, index) => index % step == step / 2).Take(20 - samples.Count));

        const int GalleryCell = 256;
        var gallery = new RgbaImage(5 * GalleryCell, 4 * GalleryCell);
        for (int index = 0; index < samples.Count; index++)
        {
            (string path, FileKind kind, long size) = samples[index];
            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            Preview preview = PreviewRenderer.Render(MeshFile.Open(path, kind));
            stopwatch.Stop();
            string name = $"{index:00}-{Path.GetFileNameWithoutExtension(path)}";
            if (preview.Main is { } main && preview.Sheet is { } sheet)
            {
                File.WriteAllBytes(Path.Combine(outputFolder, name + ".webp"), ImageCodec.EncodeWebP(main));
                File.WriteAllBytes(Path.Combine(outputFolder, name + "-sheet.webp"), ImageCodec.EncodeWebP(sheet));
                Paste(gallery, PreviewRenderer.Render(MeshFile.Open(path, kind), GalleryCell, 64).Main!, index % 5 * GalleryCell, index / 5 * GalleryCell);
            }

            MeshFacts facts = preview.Facts;
            output.WriteLine($"{name}: {kind}, {size / 1024 / 1024} MB, {facts.TriangleCount:N0} triangles, {facts.Size.X:F1} x {facts.Size.Y:F1} x {facts.Size.Z:F1} mm, {stopwatch.ElapsedMilliseconds} ms");
        }

        File.WriteAllBytes(Path.Combine(outputFolder, "gallery.png"), ImageCodec.EncodePng(gallery));
        output.WriteLine($"written to {outputFolder}");
    }

    /// <summary>
    /// Scans the library into a temporary catalog and renders every part's preview into SPRUEGOBLIN_RENDER_OUTPUT,
    /// as the app will; prints the totals, the failures and the size of the pictures.
    /// SPRUEGOBLIN_RENDER_PARALLELISM sets how many meshes are rendered at once, for measuring.
    /// </summary>
    [Fact(Explicit = true)]
    public async Task RenderPreviews_EveryPart()
    {
        Assert.NotNull(LibraryFolder);
        string outputFolder = Environment.GetEnvironmentVariable("SPRUEGOBLIN_RENDER_OUTPUT") ?? Path.Combine(Path.GetTempPath(), "SprueGoblin.Renders");
        using var data = new TemporaryFolder();
        using var catalog = new CatalogDatabase(data.Combine("catalog.db"));
        await new LibraryScanner(catalog).ScanAsync(LibraryFolder, progress: null, CancellationToken.None);
        var store = new PreviewStore(Path.Combine(outputFolder, "thumbnails"));

        int? parallelism = int.TryParse(Environment.GetEnvironmentVariable("SPRUEGOBLIN_RENDER_PARALLELISM"), out int count) ? count : null;

        PreviewRunReport report = await new PreviewWorker(catalog, store, parallelism: parallelism).RunAsync(progress: null, CancellationToken.None);

        output.WriteLine($"{report}, {parallelism?.ToString() ?? "default"} at a time");
        output.WriteLine($"{report.Triangles / Math.Max(report.Elapsed.TotalSeconds, 1):N0} triangles per second");
        long bytes = Directory.EnumerateFiles(Path.Combine(outputFolder, "thumbnails"), "*.webp", SearchOption.AllDirectories).Sum(path => new FileInfo(path).Length);
        output.WriteLine($"pictures: {bytes / 1024 / 1024} MB");
        foreach (PreviewCandidate candidate in catalog.GetPreviewCandidates().Where(candidate => candidate.HasFailed))
        {
            output.WriteLine($"failed: {candidate.Path}");
        }
    }

    /// <summary>
    /// Asks a model about ten varied kits and writes the answers to
    /// SPRUEGOBLIN_RENDER_OUTPUT/enrichment-sample-&lt;model&gt;.md.
    /// SPRUEGOBLIN_DATA is an app data folder whose previews are rendered; the answers are saved in its catalog, and
    /// its answer guide is used as the app uses it.
    /// SPRUEGOBLIN_ANSWER_LANGUAGE (e.g. "German") is the language of descriptions and tags, English by default.
    /// SPRUEGOBLIN_API_KEY is sent as a bearer token, for a llama-server started as the app starts it.
    /// SPRUEGOBLIN_ENDPOINT and SPRUEGOBLIN_MODEL choose the OpenAI-compatible server, by default Ollama through a
    /// tunnel on this machine.
    /// </summary>
    [Fact(Explicit = true)]
    public async Task Enrich_Sample()
    {
        Assert.NotNull(LibraryFolder);
        string data = Environment.GetEnvironmentVariable("SPRUEGOBLIN_DATA") ?? throw new InvalidOperationException("Set SPRUEGOBLIN_DATA.");
        string outputFolder = Environment.GetEnvironmentVariable("SPRUEGOBLIN_RENDER_OUTPUT") ?? Path.GetTempPath();
        var endpoint = new Uri(Environment.GetEnvironmentVariable("SPRUEGOBLIN_ENDPOINT") ?? "http://127.0.0.1:11434/v1/");
        string model = Environment.GetEnvironmentVariable("SPRUEGOBLIN_MODEL") ?? "gemma4:31b-it-q8_0";
        string language = Environment.GetEnvironmentVariable("SPRUEGOBLIN_ANSWER_LANGUAGE") ?? "English";
        string? only = Environment.GetEnvironmentVariable("SPRUEGOBLIN_KITS");

        string[] titles =
        [
            "Peat Walkers", "Brass Behemoth", "Bogbloats", "Grimy Remix Squad", "angry cutthroats", "nether files",
            "Lord of Storms (Unsupported)", "knight armored figure 3d model", "Rusty Robot Bodies", "Demon of Storms",
        ];

        var paths = new Core.AppPaths(data);
        using var catalog = new CatalogDatabase(paths.DatabasePath);
        await new LibraryScanner(catalog).ScanAsync(LibraryFolder, progress: null, CancellationToken.None);
        var store = new PreviewStore(paths.ThumbnailDirectory);

        // The data folder's answer guide, as the app reads it.
        Core.Enrichment.AnswerGuide guide = Core.Enrichment.AnswerGuideText.Load(paths.AnswerGuidePath)
            .WithCorrections(catalog.GetCorrectedFactions(), catalog.GetCorrectedProxyUnitTypes());
        using HttpClient http = SprueGoblin.Enrichment.OpenAiCompatibleEnricher.CreateHttpClient();
        var enricher = new SprueGoblin.Enrichment.OpenAiCompatibleEnricher(http, new SprueGoblin.Enrichment.OpenAiCompatibleOptions(endpoint, model, ApiKey: Environment.GetEnvironmentVariable("SPRUEGOBLIN_API_KEY")));

        var report = new System.Text.StringBuilder($"# Enrichment sample: {model}\n\n");
        // SPRUEGOBLIN_KITS, titles separated by "|", tries a few of the ten again.
        foreach (string title in only is null ? titles : only.Split('|'))
        {
            Core.Catalog.KitSummary kit = catalog.Search("").Single(summary => summary.Title == title);
            Core.Enrichment.EnrichmentRequest built = Core.Enrichment.EnrichmentRequestBuilder.Build(
                catalog,
                kit.Id,
                fingerprint => File.Exists(store.SheetPath(fingerprint)) ? ImageCodec.ToJpeg(File.ReadAllBytes(store.SheetPath(fingerprint))) : null,
                path => ImageCodec.ShrinkToJpeg(path, 1024),
                language);
            Core.Enrichment.EnrichmentRequest request = built with { Guide = guide };
            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                Core.Enrichment.KitEnrichment answer = await enricher.EnrichAsync(request, CancellationToken.None);
                catalog.SaveEnrichment(kit.Id, "ollama", model, answer, DateTimeOffset.UtcNow);
                string roles = string.Join(", ", answer.Parts.Take(6).Select(part => $"{part.Name}: {part.Role.ToString().ToLowerInvariant()} ({part.Description})"));
                report.Append(System.Globalization.CultureInfo.InvariantCulture, $"""
                    ## {title}
                    {request.Pictures.Count} pictures, {request.Parts.Count} parts, {stopwatch.Elapsed.TotalSeconds:F1} s

                    - **Faction:** {answer.Faction}
                    - **Unit type:** {answer.UnitType}
                    - **Stands in for:** {answer.ProxyFor}
                    - **Description:** {answer.Description}
                    - **Tags:** {string.Join(", ", answer.Tags)}
                    - **NSFW:** {answer.IsNsfw}, **confidence:** {answer.Confidence:F2}
                    - **Parts:** {roles}


                    """);
            }
            catch (Core.Enrichment.EnrichmentException e)
            {
                report.Append(System.Globalization.CultureInfo.InvariantCulture, $"## {title}\nFailed after {stopwatch.Elapsed.TotalSeconds:F1} s: {e.Message}\n\n");
            }

            output.WriteLine($"{title}: {stopwatch.Elapsed.TotalSeconds:F1} s");
        }

        // One report per model, so the answers of two models can be laid side by side.
        string modelInFileName = string.Join("-", model.Split([.. Path.GetInvalidFileNameChars(), ':']));
        string reportPath = Path.Combine(outputFolder, $"enrichment-sample-{modelInFileName}-{language.ToLowerInvariant()}.md");
        File.WriteAllText(reportPath, report.ToString());
        output.WriteLine($"written to {reportPath}");
    }

    private static void Paste(RgbaImage target, RgbaImage source, int left, int top)
    {
        for (int y = 0; y < source.Height; y++)
        {
            Array.Copy(source.Pixels, y * source.Width * 4, target.Pixels, (((top + y) * target.Width) + left) * 4, source.Width * 4);
        }
    }

    [Fact(Explicit = true)]
    public void Classify_EveryFile()
    {
        Assert.NotNull(LibraryFolder);
        Dictionary<string, int> counts = [];
        foreach (string path in Directory.EnumerateFiles(LibraryFolder, "*", SearchOption.AllDirectories))
        {
            string relativePath = Path.GetRelativePath(LibraryFolder, path);
            FileKind kind = FileClassifier.IsJunk(relativePath) ? FileKind.Junk : FileClassifier.Classify(path).Kind;
            string key = $"{Path.GetExtension(path).ToLowerInvariant()} -> {kind}";
            counts[key] = counts.GetValueOrDefault(key) + 1;
        }

        foreach ((string key, int count) in counts.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            output.WriteLine($"{count,6}  {key}");
        }
    }

    [Fact(Explicit = true)]
    public void Analyze_EveryKit()
    {
        Assert.NotNull(LibraryFolder);
        LibraryContents contents = LibraryLayout.Read(LibraryFolder);
        LibraryFile[] looseFiles = [.. contents.LooseFiles.Select(Describe)];
        KitLocation[] locations = [.. contents.KitFolders, .. LibraryLayout.LooseKits(looseFiles)];

        foreach (KitLocation location in locations)
        {
            LibraryFile[] files = [.. location.Files.Where(path => !FileClassifier.IsJunk(path)).Select(Describe)];
            Kit kit = KitAnalyzer.Analyze(LibraryFolder, location, files);
            int linkedPictures = kit.Pictures.Count(picture => picture.PictureOf is not null && picture.IsBestPicture);
            int kitPictures = kit.Pictures.Count(picture => picture.PictureOf is null && picture.IsBestPicture);
            string roles = string.Join(" ", kit.Parts.GroupBy(part => part.Role).Select(group => $"{group.Key}:{group.Count()}"));
            string support = string.Join(" ", kit.Parts.GroupBy(part => part.Support).Select(group => $"{group.Key}:{group.Count()}"));
            output.WriteLine(
                $"{kit.Title} | {kit.Source.Site} | {kit.Source.Creator} | {kit.Source.License} | {kit.Source.PublishedOn}{kit.DownloadedOn} | "
                + $"parts {kit.Parts.Count} | part pictures {linkedPictures} | kit pictures {kitPictures} | attachments {kit.Attachments.Count} | {roles} | {support}");
        }

        output.WriteLine($"{locations.Length} kits");
    }

    [Fact(Explicit = true)]
    public async Task Scan_TwiceAndSearch()
    {
        Assert.NotNull(LibraryFolder);
        using var data = new TemporaryFolder();
        using var catalog = new CatalogDatabase(data.Combine("catalog.db"));
        var scanner = new LibraryScanner(catalog);

        ScanReport first = await scanner.ScanAsync(LibraryFolder, progress: null, CancellationToken.None);
        ScanReport second = await scanner.ScanAsync(LibraryFolder, progress: null, CancellationToken.None);

        output.WriteLine($"first:  {first}");
        output.WriteLine($"second: {second}");
        foreach (IReadOnlyList<DuplicateFile> group in catalog.GetDuplicateGroups())
        {
            output.WriteLine($"duplicate ({group[0].Size / 1024} KB): {string.Join("  =  ", group.Select(file => file.RelativePath))}");
        }

        foreach (string query in new[] { "brass behemoth", "MakerMoss", "MakerSun", "backpack", "nettle", "pik gob", "jakhal" })
        {
            string titles = string.Join(", ", catalog.Search(query).Select(kit => kit.Title));
            output.WriteLine($"search \"{query}\": {titles}");
        }
    }

    private static LibraryFile Describe(string relativePath)
    {
        string path = Path.Combine(LibraryFolder!, relativePath);
        var info = new FileInfo(path);
        FileClassification classification = FileClassifier.Classify(path);
        return new LibraryFile(relativePath, info.Length, info.LastWriteTimeUtc, classification.Kind, classification.TriangleCount, Fingerprint: "");
    }
}
