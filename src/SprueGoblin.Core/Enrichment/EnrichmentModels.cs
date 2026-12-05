using SprueGoblin.Core.Scanning;

namespace SprueGoblin.Core.Enrichment;

/// <summary>A picture sent along: a contact sheet of a part, or a picture that came with the kit.</summary>
/// <param name="Caption">What the picture shows, so the model can tell the pictures apart.</param>
public sealed record EnrichmentPicture(byte[] Content, string MediaType, string Caption);

/// <param name="Name">The part's path inside the kit, e.g. "Unsupported/BB1_Body.stl".</param>
/// <param name="SizeText">"24 × 28 × 28 mm" once measured; null before.</param>
public sealed record EnrichmentPart(string Name, PartRole GuessedRole, SupportStatus Support, string? SizeText);

/// <summary>Everything a model is told about one kit. Only names, texts and pictures, never model files.</summary>
public sealed record EnrichmentRequest(
    long KitId,
    string Title,
    string Collection,
    string? Creator,
    string? Site,
    string? License,
    string? SourceDescription,
    IReadOnlyList<EnrichmentPart> Parts,
    IReadOnlyList<EnrichmentPicture> Pictures)
{
    /// <summary>
    /// The language for the description and the parts' descriptions, by its English name, e.g. "German". Faction,
    /// unit type, proxy and tags stay English, so filters work in every language; gemma mixed languages in tags.
    /// </summary>
    public string AnswerLanguage { get; init; } = "English";

    /// <summary>
    /// The kit's folder in the library, e.g. "fantasy/Goblin Warband/Spear goblins": people sort their downloads by army,
    /// so the folders above the kit often name its faction. Empty for a loose file at the top.
    /// </summary>
    public string Folder { get; init; } = "";

    /// <summary>The user's factions, unit types and notes; without one, the model names factions freely.</summary>
    public AnswerGuide Guide { get; init; } = AnswerGuide.Empty;
}

/// <param name="Name">The part's path inside the kit, as in the request.</param>
public sealed record PartEnrichment(string Name, PartRole Role, string Description);

/// <summary>What a model said about a kit.</summary>
/// <param name="ProxyFor">The official unit the kit stands in for; empty when none.</param>
/// <param name="Confidence">How sure the model says it is, from 0 to 1.</param>
public sealed record KitEnrichment(
    string Faction,
    string UnitType,
    string ProxyFor,
    string Description,
    IReadOnlyList<string> Tags,
    bool IsNsfw,
    double Confidence,
    IReadOnlyList<PartEnrichment> Parts)
{
    /// <summary>
    /// The model's answer as it came, before it was read, for a problem report; null where none was kept, as for
    /// answers from before SprueGoblin 0.3.
    /// </summary>
    public string? AnswerText { get; init; }
}

/// <summary>Turns kits into answers: a local model or Claude.</summary>
public interface IKitEnricher
{
    /// <summary>The model's name as stored with each answer, e.g. "qwen3.5:35b-a3b".</summary>
    string ModelName { get; }

    /// <summary>
    /// False while the model still has to be started, which can take minutes (the built-in AI's first start took
    /// 137 s); the queue says so meanwhile. A server someone else runs is ready.
    /// </summary>
    bool IsReady => true;

    /// <summary>
    /// True while a service on the internet asked to wait because its request limit is reached; the queue says so
    /// meanwhile, so a slow queue doesn't look stuck.
    /// </summary>
    bool IsWaitingForLimit => false;

    /// <summary>Raised when <see cref="IsWaitingForLimit"/> changes, on the context that asked the model.</summary>
    event Action? WaitingChanged
    {
        add
        {
        }

        remove
        {
        }
    }

    /// <exception cref="EnrichmentException">The model could not be reached or gave no usable answer.</exception>
    Task<KitEnrichment> EnrichAsync(EnrichmentRequest request, CancellationToken cancellationToken);
}

/// <summary>A kit could not be enriched; it stays as it was and can be tried again.</summary>
public sealed class EnrichmentException : Exception
{
    public EnrichmentException()
    {
    }

    public EnrichmentException(string message)
        : base(message)
    {
    }

    public EnrichmentException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
