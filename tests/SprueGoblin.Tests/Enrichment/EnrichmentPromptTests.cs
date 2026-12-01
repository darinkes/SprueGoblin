using System.Text.Json;
using SprueGoblin.Core.Enrichment;
using SprueGoblin.Core.Scanning;

namespace SprueGoblin.Tests.Enrichment;

public sealed class EnrichmentPromptTests
{
    /// <summary>An invented game, as a user would write it into their answer guide.</summary>
    internal static AnswerGuide Guide { get; } = AnswerGuideText.Parse("""
        [Factions]
        Goblin Warband | GOB
        Clockwork Legion | CL
        Free Cities
        Moon Goblins (Night)
        [Stands in for]
        Brass Behemoth = Monster
        Steam Walker = Vehicle
        *Siege Engine = Vehicle
        Gearwright Captain = Character
        Spear Goblins = Infantry
        Tin Soldiers = Infantry
        Warlord* = Character
        [Notes for the AI]
        Goblins of the moon tribes belong to Moon Goblins (Night).
        """);

    private static readonly EnrichmentRequest s_request = new EnrichmentRequest(
        KitId: 7,
        Title: "Rusty Spear Squad",
        Collection: "fantasy_goblins",
        Creator: "InventedSculptor",
        Site: "Thingiverse",
        License: "CC BY-NC-SA",
        SourceDescription: "Five goblins with rusty spears.",
        Parts:
        [
            new EnrichmentPart("Goblin1_No_Shield.stl", PartRole.Unknown, SupportStatus.Unknown, "24 × 28 × 28 mm"),
            new EnrichmentPart("Backpack.stl", PartRole.Backpack, SupportStatus.Unknown, null),
        ],
        Pictures: [new EnrichmentPicture([1, 2, 3], "image/webp", "Part 1, Goblin1_No_Shield.stl, from four sides")])
    { Guide = Guide };

    [Fact]
    public void Describe_IsThePrompt_WithThePicturesByCaptionAndSize()
    {
        string described = EnrichmentPrompt.Describe(s_request);

        Assert.StartsWith(EnrichmentPrompt.Build(s_request).TrimEnd(), described, StringComparison.Ordinal);
        Assert.EndsWith("\n\nPictures:\n- Part 1, Goblin1_No_Shield.stl, from four sides (image/webp, 3 bytes)", described, StringComparison.Ordinal);
    }

    [Fact]
    public void Prompt_NamesTheKitsFactsAndNumbersTheParts()
    {
        string prompt = EnrichmentPrompt.Build(s_request);

        Assert.Contains("Title: Rusty Spear Squad", prompt, StringComparison.Ordinal);
        Assert.Contains("Creator: InventedSculptor", prompt, StringComparison.Ordinal);
        Assert.Contains("Five goblins with rusty spears.", prompt, StringComparison.Ordinal);
        Assert.Contains("1. Goblin1_No_Shield.stl (24 × 28 × 28 mm)", prompt, StringComparison.Ordinal);
        Assert.Contains("2. Backpack.stl (guessed: backpack)", prompt, StringComparison.Ordinal);
        Assert.Contains("Picture 1: Part 1, Goblin1_No_Shield.stl, from four sides", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void Prompt_AsksForTheAnswerInTheUsersLanguage_ButKeepsOfficialNames()
    {
        string german = EnrichmentPrompt.Build(s_request with { AnswerLanguage = "German" });
        string english = EnrichmentPrompt.Build(s_request);

        Assert.Contains("Write the description and the parts' descriptions in German.", german, StringComparison.Ordinal);
        Assert.Contains("faction, unit_type, proxy_for and tags in English", german, StringComparison.Ordinal);
        Assert.Contains("Fünf Skelettkrieger in Laufposen, wahlweise mit Schwert oder Speer.", german, StringComparison.Ordinal);
        Assert.Contains("Write every ordinary word in German", german, StringComparison.Ordinal);
        Assert.DoesNotContain("Write the description", english, StringComparison.Ordinal);
        Assert.DoesNotContain("Fünf Skelettkrieger", english, StringComparison.Ordinal);
    }

    [Fact]
    public void Prompt_AsksForAShortPlainDescription()
    {
        string prompt = EnrichmentPrompt.Build(s_request);

        Assert.Contains("one short sentence (10 to 20 words)", prompt, StringComparison.Ordinal);
        Assert.Contains("\"various\"", prompt, StringComparison.Ordinal);
        Assert.Contains("short noun phrase (2 to 6 words)", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void Prompt_AddsTheUsersNotes_AndShipsNoGameOfItsOwn()
    {
        string prompt = EnrichmentPrompt.Build(s_request);
        string withoutGuide = EnrichmentPrompt.Build(s_request with { Guide = AnswerGuide.Empty });

        Assert.Contains("Goblins of the moon tribes belong to Moon Goblins (Night).", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("Notes on the games", withoutGuide, StringComparison.Ordinal);
        Assert.Contains("as players name it", withoutGuide, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Banner bearer GOB banner", "Short names in this kit: GOB = Goblin Warband")]
    [InlineData("Gwen the goblin queen", null)]
    [InlineData("what we printed", null)]
    [InlineData("CL_Tin_Soldier", "Short names in this kit: CL = Clockwork Legion")]
    public void Prompt_NamesTheShortNamesTheKitUses_AndNoOthers(string title, string? expected)
    {
        // A list of all short names made gemma see one faction everywhere; only a kit that says GOB hears it. Part file
        // names don't count: a part's name says what it was cut from, not the kit's army.
        string prompt = EnrichmentPrompt.Build(s_request with { Title = title, Collection = "fantasy", Folder = "fantasy/kit", SourceDescription = null });

        if (expected is null)
        {
            Assert.DoesNotContain("Short names", prompt, StringComparison.Ordinal);
        }
        else
        {
            Assert.Contains(expected, prompt, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Prompt_LeavesOutWhatIsUnknown()
    {
        EnrichmentRequest bare = s_request with { Creator = null, Site = null, License = null, SourceDescription = null };

        string prompt = EnrichmentPrompt.Build(bare);

        Assert.DoesNotContain("Creator:", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("License:", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void Prompt_ForAHugeKit_ListsOnlySomeParts()
    {
        EnrichmentPart[] parts = [.. Enumerable.Range(1, 300).Select(index => new EnrichmentPart($"bit {index}.stl", PartRole.Unknown, SupportStatus.Unknown, null))];

        string prompt = EnrichmentPrompt.Build(s_request with { Parts = parts });

        Assert.Contains($"{EnrichmentPrompt.MaximumListedParts}. bit {EnrichmentPrompt.MaximumListedParts}.stl", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain($"{EnrichmentPrompt.MaximumListedParts + 1}. bit", prompt, StringComparison.Ordinal);
        Assert.Contains("and 220 more parts", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void Schema_IsValidJson()
    {
        using var schema = JsonDocument.Parse(EnrichmentPrompt.AnswerSchema(Guide));

        Assert.Equal("object", schema.RootElement.GetProperty("type").GetString());
    }

    [Fact]
    public void Answer_IsReadWithItsParts()
    {
        const string Answer = """
            {"faction":"Goblin Warband","unit_type":"Infantry","proxy_for":"Spear Goblins","description":"Five goblins.",
             "tags":["goblin","spear","  ","Goblin"],"nsfw":false,"confidence":0.8,
             "parts":[{"number":1,"role":"model","description":"A kneeling goblin."},
                      {"number":2,"role":"backpack","description":"A pack."},
                      {"number":9,"role":"arm","description":"No such part."},
                      {"number":1,"role":"nonsense","description":"Twice."}]}
            """;

        KitEnrichment enrichment = EnrichmentPrompt.ReadAnswer(Answer, s_request);

        Assert.Equal("Goblin Warband", enrichment.Faction);
        Assert.Equal("Spear Goblins", enrichment.ProxyFor);
        Assert.Equal(["goblin", "spear"], enrichment.Tags);
        Assert.Equal(0.8, enrichment.Confidence);
        Assert.Equal(
            [new PartEnrichment("Goblin1_No_Shield.stl", PartRole.Model, "A kneeling goblin."), new PartEnrichment("Backpack.stl", PartRole.Backpack, "A pack.")],
            enrichment.Parts);
    }

    [Theory]
    [InlineData(PartRole.Arm, "model", PartRole.Arm)]
    [InlineData(PartRole.Leg, "other", PartRole.Leg)]
    [InlineData(PartRole.Backpack, "weapon", PartRole.Backpack)]
    [InlineData(PartRole.Weapon, "model", PartRole.Model)]
    [InlineData(PartRole.Base, "model", PartRole.Model)]
    [InlineData(PartRole.Unknown, "arm", PartRole.Arm)]
    public void PartRole_FromAClearName_BeatsTheModel(PartRole guessed, string answered, PartRole expected)
    {
        // "LEGS_A" is a leg whatever the model says; a file named after its gun can be a whole soldier.
        EnrichmentRequest request = s_request with { Parts = [new EnrichmentPart("part.stl", guessed, SupportStatus.Unknown, null)] };
        string answer = $$"""{"faction":"","unit_type":"","proxy_for":"","description":"","tags":[],"nsfw":false,"confidence":0.5,"parts":[{"number":1,"role":"{{answered}}","description":""}]}""";

        KitEnrichment enrichment = EnrichmentPrompt.ReadAnswer(answer, request);

        Assert.Equal(expected, Assert.Single(enrichment.Parts).Role);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[1, 2]")]
    [InlineData("{\"faction\": 5}")]
    public void BrokenAnswer_IsReported(string answer)
    {
        Assert.Throws<EnrichmentException>(() => EnrichmentPrompt.ReadAnswer(answer, s_request));
    }

    [Fact]
    public void Schema_AllowsOnlyTheListedFactionsAndUnitTypes()
    {
        // Free text split one kind of kit into "Goblins", "Night Goblins" and "Moon Goblins (Night)".
        using var schema = JsonDocument.Parse(EnrichmentPrompt.AnswerSchema(Guide));
        JsonElement properties = schema.RootElement.GetProperty("properties");

        string?[] factions = [.. properties.GetProperty("faction").GetProperty("enum").EnumerateArray().Select(name => name.GetString())];
        string?[] unitTypes = [.. properties.GetProperty("unit_type").GetProperty("enum").EnumerateArray().Select(name => name.GetString())];

        Assert.Equal(["", .. Guide.Factions], factions);
        Assert.Equal(["", .. Guide.UnitTypes], unitTypes);
    }

    [Fact]
    public void Prompt_ListsTheFactionsToChooseFrom()
    {
        // The schema's list becomes a grammar the model never reads: it wrote "Moss…" and the grammar made that
        // "Molten Kin", the only listed name that starts the same way.
        string prompt = EnrichmentPrompt.Build(s_request);
        string withoutList = EnrichmentPrompt.Build(s_request with { Guide = AnswerGuide.Empty });

        Assert.Contains("Factions: Goblin Warband; Clockwork Legion; Free Cities; Moon Goblins (Night).", prompt);
        Assert.DoesNotContain("Factions:", withoutList);
    }

    [Fact]
    public void Schema_WithoutAFactionList_LetsTheModelNameIt()
    {
        using var schema = JsonDocument.Parse(EnrichmentPrompt.AnswerSchema(AnswerGuide.Empty));
        JsonElement faction = schema.RootElement.GetProperty("properties").GetProperty("faction");

        Assert.False(faction.TryGetProperty("enum", out _));
    }

    [Fact]
    public void Schema_TakesNamesWithQuotes()
    {
        // The names are the user's now; one may well hold a quote.
        AnswerGuide guide = AnswerGuideText.Parse("[Factions]\nThe \"Brass\" Court\n");

        using var schema = JsonDocument.Parse(EnrichmentPrompt.AnswerSchema(guide));

        Assert.Contains("The \"Brass\" Court", schema.RootElement.GetProperty("properties").GetProperty("faction").GetProperty("enum").EnumerateArray().Select(name => name.GetString()));
    }

    [Theory]
    [InlineData("Goblin Warband", "Goblin Warband")]
    [InlineData(" goblin warband ", "Goblin Warband")]
    [InlineData("moon goblins (night)", "Moon Goblins (Night)")]
    [InlineData("Goblins", "")]
    [InlineData("Night Goblins", "")]
    [InlineData("", "")]
    public void Answer_KeepsOnlyAListedFaction(string answered, string expected)
    {
        // A server that ignores the schema may answer anything; an odd name would make a filter of its own.
        string answer = $$"""{"faction":"{{answered}}","unit_type":"","proxy_for":"","description":"","tags":[],"nsfw":false,"confidence":0.5,"parts":[]}""";

        Assert.Equal(expected, EnrichmentPrompt.ReadAnswer(answer, s_request).Faction);
    }

    [Theory]
    [InlineData("Spear Goblins", "Spear Goblins")]
    [InlineData("Clockwork Legion", "")]
    [InlineData("clockwork legion", "")]
    [InlineData("Rusty Spear Squad", "Rusty Spear Squad")]
    public void Answer_DropsAProxyThatIsAFaction_ButKeepsTheTitle(string answered, string expected)
    {
        // Told not to in the prompt, gemma did it more often: naming the mistake primed it. A check can't prime.
        // The title stays: kits named after their unit lost their right proxy to a title check.
        string answer = $$"""{"faction":"","unit_type":"","proxy_for":"{{answered}}","description":"","tags":[],"nsfw":false,"confidence":0.5,"parts":[]}""";

        Assert.Equal(expected, EnrichmentPrompt.ReadAnswer(answer, s_request).ProxyFor);
    }

    [Theory]
    [InlineData("Brass Behemoth", "Character", "Monster")]
    [InlineData("brass behemoth", "Character", "Monster")]
    [InlineData("Warlord of the Moon", "Monster", "Character")]
    [InlineData("Steam Walker", "Monster", "Vehicle")]
    [InlineData("Great Siege Engine", "Monster", "Vehicle")]
    [InlineData("Tin Soldiers", "Vehicle", "Infantry")]
    [InlineData("Spear Goblins", "Bits", "Bits")]
    [InlineData("Steam Walker", "Bits", "Bits")]
    [InlineData("Gearwright Captain", "Bits", "Character")]
    [InlineData("Brass Behemoth", "Bits", "Monster")]
    [InlineData("Some Remix", "Bits", "Bits")]
    [InlineData("", "Infantry", "Infantry")]
    public void AUnitTheGuideNames_SettlesTheUnitType(string proxy, string answered, string expected)
    {
        // Five prompt wordings each fixed two kits and broke as many; a table of plain cases can't break others.
        // A bits kit names the unit its bits are for, troops or a vehicle: "Bits" stays; a hero is no bits kit.
        string answer = $$"""{"faction":"","unit_type":"{{answered}}","proxy_for":"{{proxy}}","description":"","tags":[],"nsfw":false,"confidence":0.5,"parts":[]}""";

        Assert.Equal(expected, EnrichmentPrompt.ReadAnswer(answer, s_request).UnitType);
    }

    [Theory]
    [InlineData("Infantry", "Infantry")]
    [InlineData("monster", "Monster")]
    [InlineData("Troops", "")]
    public void Answer_KeepsOnlyAListedUnitType(string answered, string expected)
    {
        string answer = $$"""{"faction":"","unit_type":"{{answered}}","proxy_for":"","description":"","tags":[],"nsfw":false,"confidence":0.5,"parts":[]}""";

        Assert.Equal(expected, EnrichmentPrompt.ReadAnswer(answer, s_request).UnitType);
    }

    [Fact]
    public void Prompt_NamesTheKitsFolders()
    {
        string prompt = EnrichmentPrompt.Build(s_request with { Folder = "fantasy_goblins/Moon/Rusty Spear Squad" });

        Assert.Contains("Folder: fantasy_goblins/Moon/Rusty Spear Squad", prompt, StringComparison.Ordinal);
        Assert.Contains("Folder names often name the faction", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void AnswerInACodeFence_IsStillRead()
    {
        // Some servers ignore the schema and wrap the JSON in Markdown.
        string answer = "```json\n{\"faction\":\"Goblin Warband\",\"unit_type\":\"\",\"proxy_for\":\"\",\"description\":\"\",\"tags\":[],\"nsfw\":false,\"confidence\":1}\n```";

        Assert.Equal("Goblin Warband", EnrichmentPrompt.ReadAnswer(answer, s_request).Faction);
    }

    [Fact]
    public void Answer_WithoutAFactionList_KeepsTheModelsFaction()
    {
        string answer = """{"faction":"Lizard Kings","unit_type":"","proxy_for":"","description":"","tags":[],"nsfw":false,"confidence":0.5,"parts":[]}""";

        Assert.Equal("Lizard Kings", EnrichmentPrompt.ReadAnswer(answer, s_request with { Guide = AnswerGuide.Empty }).Faction);
    }
}
