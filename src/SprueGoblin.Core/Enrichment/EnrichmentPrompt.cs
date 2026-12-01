using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using SprueGoblin.Core.Resources;
using SprueGoblin.Core.Scanning;

namespace SprueGoblin.Core.Enrichment;

/// <summary>
/// The question every provider asks and how its answer is read, so a local model and Claude are asked alike and
/// their answers can be compared.
/// </summary>
public static class EnrichmentPrompt
{
    /// <summary>
    /// Stored with every answer. Raise it when a change to the question makes earlier answers worth redoing; the
    /// library then marks those kits, so the user can describe them again. 1: factions and unit types from lists.
    /// 2: the factions named in the question too, not only in the schema; the closest unit as the proxy.
    /// </summary>
    public const int Version = 2;

    /// <summary>A kit with hundreds of parts would drown the question; the first ones show what kind of kit it is.</summary>
    public const int MaximumListedParts = 80;

    private const int MaximumSourceDescription = 1500;
    private const int MaximumTags = 12;

    // A file called "LEGS_A" is a leg whatever a model says; the first sample called it a whole model. Weapon and
    // base names mislead (a file named after its gun can be a whole soldier, one called "no base" can be anything),
    // so there the model decides.
    private static readonly HashSet<PartRole> s_rolesNamesTellReliably =
        [PartRole.Head, PartRole.Torso, PartRole.Arm, PartRole.Leg, PartRole.Backpack, PartRole.Shoulder, PartRole.Wing, PartRole.Shield];

    private static readonly string[] s_roles =
        ["head", "torso", "arm", "leg", "backpack", "shoulder", "wing", "shield", "weapon", "base", "model", "other"];

    /// <summary>
    /// The JSON schema the answer must follow; OpenAI's strict mode wants every field required. Faction and unit type
    /// are held to the guide's lists, the faction only when the user keeps one.
    /// </summary>
    public static string AnswerSchema(AnswerGuide guide)
    {
        return $$"""
        {
          "type": "object",
          "properties": {
            "faction": {{StringField(guide.Factions)}},
            "unit_type": {{StringField(guide.UnitTypes)}},
            "proxy_for": { "type": "string" },
            "description": { "type": "string" },
            "tags": { "type": "array", "items": { "type": "string" } },
            "nsfw": { "type": "boolean" },
            "confidence": { "type": "number" },
            "parts": {
              "type": "array",
              "items": {
                "type": "object",
                "properties": {
                  "number": { "type": "integer" },
                  "role": { "type": "string", "enum": [{{EnumValues(s_roles)}}] },
                  "description": { "type": "string" }
                },
                "required": ["number", "role", "description"],
                "additionalProperties": false
              }
            }
          },
          "required": ["faction", "unit_type", "proxy_for", "description", "tags", "nsfw", "confidence", "parts"],
          "additionalProperties": false
        }
        """;
    }

    /// <summary>
    /// The question as text for a person to read: the prompt, then the pictures by caption and size, since their
    /// data is no use in a log or a problem report.
    /// </summary>
    public static string Describe(EnrichmentRequest request)
    {
        StringBuilder described = new StringBuilder(Build(request).TrimEnd()).Append("\n\nPictures:");
        foreach (EnrichmentPicture picture in request.Pictures)
        {
            described.Append(CultureInfo.InvariantCulture, $"\n- {picture.Caption} ({picture.MediaType}, {picture.Content.Length} bytes)");
        }

        return described.ToString();
    }

    public static string Build(EnrichmentRequest request)
    {
        AnswerGuide guide = request.Guide;
        var prompt = new StringBuilder();
        prompt.AppendLine("""
            You catalog 3D-printable miniatures for tabletop wargames and roleplaying games.
            Below are the facts of one downloaded kit and pictures of its main parts, each rendered in plain grey
            from four sides (front, front left, front right, back). Pictures that came with the kit may follow.
            Answer with JSON:
            """);
        prompt.AppendLine(guide.HasFactionList
            ? """
            - faction: the most specific faction of the list below that fits, spelled as listed; empty if unclear or
              none fits. Folder names often name the faction: trust them when the pictures agree.
            """
            : """
            - faction: the most specific faction or army the kit belongs to, as players name it; empty if unclear.
              Folder names often name the faction: trust them when the pictures agree.
            """);
        prompt.AppendLine(CultureInfo.InvariantCulture, $"- unit_type: {string.Join(", ", guide.UnitTypes)}.");
        if (guide.UnitTypes.Contains("Bits"))
        {
            prompt.AppendLine("  Bits means mostly loose parts for building and converting rather than ready miniatures.");
        }

        prompt.AppendLine("""
            - proxy_for: the closest official unit of that same faction this kit can stand in for; empty only if none
              comes close.
            - description: one short sentence (10 to 20 words), the way an experienced hobbyist would describe the
              kit to a friend: concrete and plain. Start with what the kit is, not with "A set of" or "A collection
              of". Name what is in it; no filler words such as "various", "different", "diverse", "numerous", "a
              variety of", "including" or "highly detailed". Keep names of factions, units, characters and named
              wargear as the game's own books spell them.
            - tags: up to 10 short lowercase search words: weapons, pose, role, notable features.
            - nsfw: true for nudity or sexual content.
            - confidence: from 0 to 1, how sure you are about faction and proxy. Above 0.9 only when name or
              pictures make the unit plain; around 0.5 when you are guessing.
            - parts: for each numbered part, its role and a short noun phrase (2 to 6 words) on it, e.g. "arm with
              book", "left arm, variant A1". When the file name says what a part
              is (arm, leg, head, body, backpack), that is its role. "model" is a complete miniature in one file,
              "other" anything that fits no role.
            """);

        if (request.AnswerLanguage != "English")
        {
            prompt.AppendLine(CultureInfo.InvariantCulture, $"""
                Write the description and the parts' descriptions in {request.AnswerLanguage}.
                Keep faction, unit_type, proxy_for and tags in English, as the names players search for.
                Inside the description, keep proper names in English: factions, units, characters and named wargear as
                the game's own books spell them. Write every ordinary word in {request.AnswerLanguage}, also for
                weapons, armour and body parts.
                """);
        }

        // Examples anchor the tone better than rules; the first answers in German read like a catalogue.
        if (request.AnswerLanguage == "German")
        {
            prompt.AppendLine("""
                Examples: "Zwergenkanone mit Bedienmannschaft, Munitionskisten und zwei Rohren zum Austauschen." /
                "Fünf Skelettkrieger in Laufposen, wahlweise mit Schwert oder Speer." Part notes:
                "Arm mit Pistole", "Linker Arm, Variante A1". Ordinary words in German: Stab, Schwert, Dolch, Sense,
                Flügel, Rüstung. Avoid "verschiedene", "diverse", "zahlreiche" and "eine Vielzahl von".
                """);
        }

        if (guide.Notes.Length > 0)
        {
            prompt.AppendLine("Notes on the games in this library:");
            prompt.AppendLine(guide.Notes);
        }

        // The schema's list turns into a grammar the model never reads, so the names go into the question too. Without
        // them, gemma began "Moss…" and the grammar made it "Molten Kin". With them, it left half the proxies empty
        // until the proxy's line asked for the closest unit.
        if (guide.HasFactionList)
        {
            prompt.AppendLine(CultureInfo.InvariantCulture, $"Factions: {string.Join("; ", guide.Factions)}.");
        }

        prompt.AppendLine("Facts:");
        AppendFact(prompt, "Title", request.Title);
        AppendFact(prompt, "Collection folder", request.Collection);
        AppendFact(prompt, "Folder", request.Folder);
        AppendFact(prompt, "Creator", request.Creator);
        AppendFact(prompt, "Source", request.Site);
        AppendFact(prompt, "License", request.License);
        AppendFact(prompt, "Description from the download", Shorten(request.SourceDescription, MaximumSourceDescription));
        IReadOnlyList<(string ShortName, string Faction)> shortNames = guide.ShortNamesIn(
            [request.Title, request.Collection, request.Folder, request.SourceDescription]);
        if (shortNames.Count > 0)
        {
            AppendFact(prompt, "Short names in this kit", string.Join(", ", shortNames.Select(entry => $"{entry.ShortName} = {entry.Faction}")));
        }

        prompt.AppendLine(CultureInfo.InvariantCulture, $"Parts ({request.Parts.Count}):");
        for (int index = 0; index < Math.Min(request.Parts.Count, MaximumListedParts); index++)
        {
            prompt.AppendLine(CultureInfo.InvariantCulture, $"{index + 1}. {DescribePart(request.Parts[index])}");
        }

        if (request.Parts.Count > MaximumListedParts)
        {
            prompt.AppendLine(CultureInfo.InvariantCulture, $"... and {request.Parts.Count - MaximumListedParts} more parts, not listed.");
        }

        for (int index = 0; index < request.Pictures.Count; index++)
        {
            prompt.AppendLine(CultureInfo.InvariantCulture, $"Picture {index + 1}: {request.Pictures[index].Caption}");
        }

        return prompt.ToString();
    }

    /// <summary>Reads a model's answer; parts are matched to the request by their numbers.</summary>
    /// <exception cref="EnrichmentException">The answer is no JSON object of the expected shape.</exception>
    public static KitEnrichment ReadAnswer(string answer, EnrichmentRequest request)
    {
        Answer? parsed;
        try
        {
            parsed = JsonSerializer.Deserialize(StripCodeFence(answer), EnrichmentJsonContext.Default.Answer);
        }
        catch (JsonException e)
        {
            throw new EnrichmentException(EnrichmentStrings.AnswerNotJson, e);
        }

        if (parsed is null)
        {
            throw new EnrichmentException(EnrichmentStrings.EmptyAnswer);
        }

        string proxy = Proxy(parsed.ProxyFor, request.Guide);
        AnswerGuide guide = request.Guide;
        string unitType = guide.UnitType(parsed.UnitType);

        // A bits kit names the unit its bits are for, troops or a vehicle; that unit's type is not the kit's. A named
        // hero or a big monster is not sold as loose bits: "Bits" there was the model splitting hairs over parts.
        if (guide.UnitTypeOfProxy(proxy) is { } known && (unitType != "Bits" || known is "Character" or "Monster"))
        {
            unitType = known;
        }

        return new KitEnrichment(
            Faction: guide.Faction(parsed.Faction),
            UnitType: unitType,
            ProxyFor: proxy,
            Description: parsed.Description?.Trim() ?? "",
            Tags: CleanTags(parsed.Tags),
            IsNsfw: parsed.Nsfw,
            Confidence: Math.Clamp(parsed.Confidence, 0, 1),
            Parts: MatchParts(parsed.Parts, request.Parts));
    }

    /// <summary>A string field, held to the names when there are any; an empty answer is always allowed.</summary>
    private static string StringField(IReadOnlyList<string> names)
    {
        return names.Count == 0 ? """{ "type": "string" }""" : $$"""{ "type": "string", "enum": [{{EnumValues(["", .. names])}}] }""";
    }

    /// <summary>The names as JSON strings for an "enum"; the user's names may hold quotes.</summary>
    private static string EnumValues(IEnumerable<string> names)
    {
        return string.Join(", ", names.Select(name => $"\"{JsonEncodedText.Encode(name)}\""));
    }

    /// <summary>
    /// A proxy names an official unit; one that names a faction says nothing and would show as a wrong answer, so it
    /// is dropped. Done here, not in the prompt: naming the mistake there made gemma make it more often. A proxy equal
    /// to the title is kept: kits are often named after their unit.
    /// </summary>
    private static string Proxy(string? answered, AnswerGuide guide)
    {
        string proxy = answered?.Trim() ?? "";
        return guide.IsFaction(proxy) ? "" : proxy;
    }

    private static void AppendFact(StringBuilder prompt, string label, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            prompt.AppendLine(CultureInfo.InvariantCulture, $"{label}: {value.Trim()}");
        }
    }

    private static string? Shorten(string? text, int maximumLength)
    {
        return text is { Length: > 0 } && text.Length > maximumLength ? text[..maximumLength] + "…" : text;
    }

    private static string DescribePart(EnrichmentPart part)
    {
        List<string> notes = [];
        if (part.GuessedRole != PartRole.Unknown)
        {
            notes.Add($"guessed: {part.GuessedRole.ToString().ToLowerInvariant()}");
        }

        if (part.Support != SupportStatus.Unknown)
        {
            notes.Add(part.Support.ToString().ToLowerInvariant());
        }

        if (part.SizeText is { } size)
        {
            notes.Add(size);
        }

        return notes.Count == 0 ? part.Name : $"{part.Name} ({string.Join("; ", notes)})";
    }

    /// <summary>Some servers ignore the schema and wrap the JSON in a Markdown code fence.</summary>
    private static string StripCodeFence(string answer)
    {
        string text = answer.Trim();
        if (!text.StartsWith("```", StringComparison.Ordinal))
        {
            return text;
        }

        int firstLineEnd = text.IndexOf('\n', StringComparison.Ordinal);
        int fenceEnd = text.LastIndexOf("```", StringComparison.Ordinal);
        return firstLineEnd > 0 && fenceEnd > firstLineEnd ? text[(firstLineEnd + 1)..fenceEnd].Trim() : text;
    }

    private static List<string> CleanTags(IReadOnlyList<string>? tags)
    {
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        return [.. (tags ?? []).Select(tag => tag.Trim()).Where(tag => tag.Length > 0 && seen.Add(tag)).Take(MaximumTags)];
    }

    /// <summary>Each known part once, in the answer's order; numbers that name no part are dropped.</summary>
    private static List<PartEnrichment> MatchParts(IReadOnlyList<AnswerPart>? answered, IReadOnlyList<EnrichmentPart> parts)
    {
        List<PartEnrichment> matched = [];
        HashSet<int> seen = [];
        foreach (AnswerPart part in answered ?? [])
        {
            bool isKnown = part.Number >= 1 && part.Number <= Math.Min(parts.Count, MaximumListedParts);
            if (isKnown && seen.Add(part.Number))
            {
                EnrichmentPart asked = parts[part.Number - 1];
                PartRole role = s_rolesNamesTellReliably.Contains(asked.GuessedRole) ? asked.GuessedRole : ToRole(part.Role);
                matched.Add(new PartEnrichment(asked.Name, role, part.Description?.Trim() ?? ""));
            }
        }

        return matched;
    }

    private static PartRole ToRole(string? role)
    {
        return Enum.TryParse(role, ignoreCase: true, out PartRole parsed) ? parsed : PartRole.Unknown;
    }

    internal sealed record Answer(
        string? Faction,
        string? UnitType,
        string? ProxyFor,
        string? Description,
        IReadOnlyList<string>? Tags,
        bool Nsfw,
        double Confidence,
        IReadOnlyList<AnswerPart>? Parts);

    internal sealed record AnswerPart(int Number, string? Role, string? Description);
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower)]
[JsonSerializable(typeof(EnrichmentPrompt.Answer))]
internal sealed partial class EnrichmentJsonContext : JsonSerializerContext;
