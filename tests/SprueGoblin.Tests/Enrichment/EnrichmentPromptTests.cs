using SprueGoblin.Core.Enrichment;
using SprueGoblin.Core.Scanning;

namespace SprueGoblin.Tests.Enrichment;

public sealed class EnrichmentPromptTests
{
    private static readonly EnrichmentRequest s_request = new(
        KitId: 7,
        Title: "Grimy Remix Squad",
        Collection: "cinder_soldier_generic",
        Creator: "SculptorMike",
        Site: "Thingiverse",
        License: "CC BY-NC-SA",
        SourceDescription: "Five soldiers with pike knives.",
        Parts:
        [
            new EnrichmentPart("Goblin1_No_Shield.stl", PartRole.Unknown, SupportStatus.Unknown, "24 × 28 × 28 mm"),
            new EnrichmentPart("Backpack.stl", PartRole.Backpack, SupportStatus.Unknown, null),
        ],
        Pictures: [new EnrichmentPicture([1, 2, 3], "image/webp", "Part 1, Goblin1_No_Shield.stl, from four sides")]);

    [Fact]
    public void Prompt_NamesTheKitsFactsAndNumbersTheParts()
    {
        string prompt = EnrichmentPrompt.Build(s_request);

        Assert.Contains("Title: Grimy Remix Squad", prompt, StringComparison.Ordinal);
        Assert.Contains("Creator: SculptorMike", prompt, StringComparison.Ordinal);
        Assert.Contains("Five soldiers with pike knives.", prompt, StringComparison.Ordinal);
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
        Assert.Contains("Fünf Line Troopers in Laufposen, wahlweise mit Blade oder Kettenschwert.", german, StringComparison.Ordinal);
        Assert.Contains("Write every ordinary word in German", german, StringComparison.Ordinal);
        Assert.DoesNotContain("Write the description", english, StringComparison.Ordinal);
        Assert.DoesNotContain("Fünf Line Troopers", english, StringComparison.Ordinal);
    }

    [Fact]
    public void Prompt_AsksForAShortPlainDescription()
    {
        string prompt = EnrichmentPrompt.Build(s_request);

        Assert.Contains("one short sentence (10 to 20 words)", prompt, StringComparison.Ordinal);
        Assert.Contains("\"various\"", prompt, StringComparison.Ordinal);
        Assert.Contains("short noun phrase (2 to 6 words)", prompt, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Hidden cult banner bearer HB banner", "Short names in this kit: HB = Hidden Brood")]
    [InlineData("Trio of Silk Dancers", null)]
    [InlineData("what we printed", null)]
    [InlineData("DG_Pike_Soldier", "Short names in this kit: DG = Dusk Guard")]
    [InlineData("csm terminator", "Short names in this kit: CL = Cinder Legion")]
    public void Prompt_NamesTheShortNamesTheKitUses_AndNoOthers(string title, string? expected)
    {
        // A list of all short names made gemma call devilettes Hidden Brood; only a kit that says HB hears it.
        // Part file names don't count: "csm_Zerk_head" says what a Berserker was cut from, not its army.
        string prompt = EnrichmentPrompt.Build(s_request with { Title = title, Collection = "cinder", Folder = "cinder/kit", SourceDescription = null });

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
        using var schema = System.Text.Json.JsonDocument.Parse(EnrichmentPrompt.AnswerSchema);

        Assert.Equal("object", schema.RootElement.GetProperty("type").GetString());
    }

    [Fact]
    public void Answer_IsReadWithItsParts()
    {
        const string Answer = """
            {"faction":"Dusk Guard","unit_type":"Infantry","proxy_for":"Pike Goblins","description":"Five pike goblins.",
             "tags":["nettle","pike soldier","  ","Nettle"],"nsfw":false,"confidence":0.8,
             "parts":[{"number":1,"role":"model","description":"A kneeling soldier."},
                      {"number":2,"role":"backpack","description":"A pack."},
                      {"number":9,"role":"arm","description":"No such part."},
                      {"number":1,"role":"nonsense","description":"Twice."}]}
            """;

        KitEnrichment enrichment = EnrichmentPrompt.ReadAnswer(Answer, s_request);

        Assert.Equal("Dusk Guard", enrichment.Faction);
        Assert.Equal("Pike Goblins", enrichment.ProxyFor);
        Assert.Equal(["nettle", "pike soldier"], enrichment.Tags);
        Assert.Equal(0.8, enrichment.Confidence);
        Assert.Equal(
            [new PartEnrichment("Goblin1_No_Shield.stl", PartRole.Model, "A kneeling soldier."), new PartEnrichment("Backpack.stl", PartRole.Backpack, "A pack.")],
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
        // "A1_LEGS" is a leg whatever the model says; "Templar blade 1" is a whole soldier, not a weapon.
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
        // Free text split one god's devils into "Kiln", "Cinder" and "Cinder Devils (Kiln)".
        using var schema = System.Text.Json.JsonDocument.Parse(EnrichmentPrompt.AnswerSchema);
        System.Text.Json.JsonElement properties = schema.RootElement.GetProperty("properties");

        string?[] factions = [.. properties.GetProperty("faction").GetProperty("enum").EnumerateArray().Select(name => name.GetString())];
        string?[] unitTypes = [.. properties.GetProperty("unit_type").GetProperty("enum").EnumerateArray().Select(name => name.GetString())];

        Assert.Equal(["", .. AnswerLists.Factions], factions);
        Assert.Equal(["", .. AnswerLists.UnitTypes], unitTypes);
        Assert.Contains("Cinder Devils (Kiln)", factions);
        Assert.Contains("Storm Guard", factions);
        Assert.Equal(AnswerLists.Factions.Count, AnswerLists.Factions.Distinct().Count());
    }

    [Theory]
    [InlineData("Dusk Guard", "Dusk Guard")]
    [InlineData(" dusk guard ", "Dusk Guard")]
    [InlineData("cinder devils (nettle)", "Cinder Devils (Nettle)")]
    [InlineData("Kiln", "")]
    [InlineData("Nettle Devils", "")]
    [InlineData("", "")]
    public void Answer_KeepsOnlyAListedFaction(string answered, string expected)
    {
        // A server that ignores the schema may answer anything; an odd name would make a filter of its own.
        string answer = $$"""{"faction":"{{answered}}","unit_type":"","proxy_for":"","description":"","tags":[],"nsfw":false,"confidence":0.5,"parts":[]}""";

        Assert.Equal(expected, EnrichmentPrompt.ReadAnswer(answer, s_request).Faction);
    }

    [Theory]
    [InlineData("Pike Goblins", "Pike Goblins")]
    [InlineData("Cinder Legion", "")]
    [InlineData("cinder star knight", "")]
    [InlineData("Grimy Remix Squad", "Grimy Remix Squad")]
    public void Answer_DropsAProxyThatIsAFaction_ButKeepsTheTitle(string answered, string expected)
    {
        // Told not to in the prompt, gemma did it more often: naming the mistake primed it. A check can't prime.
        // The title stays: Peat Walkers, Brass Behemoth and Shriekers lost their right proxy to a title check.
        string answer = $$"""{"faction":"","unit_type":"","proxy_for":"{{answered}}","description":"","tags":[],"nsfw":false,"confidence":0.5,"parts":[]}""";

        Assert.Equal(expected, EnrichmentPrompt.ReadAnswer(answer, s_request).ProxyFor);
    }

    [Theory]
    [InlineData("Lord of Storms", "Character", "Monster")]
    [InlineData("lord of storms", "Character", "Monster")]
    [InlineData("Devil Prince of Nettle", "Character", "Monster")]
    [InlineData("Hearth Golem", "Monster", "Vehicle")]
    [InlineData("Cinder Walker", "Monster", "Vehicle")]
    [InlineData("Melders", "Vehicle", "Infantry")]
    [InlineData("Lord of Discord on Steel Spider", "Vehicle", "Character")]
    [InlineData("Pike Goblins", "Vehicle", "Infantry")]
    [InlineData("Pike Goblins", "Bits", "Bits")]
    [InlineData("Hearth Golem", "Bits", "Bits")]
    [InlineData("Cinder Lord", "Bits", "Character")]
    [InlineData("Lord of Storms", "Bits", "Monster")]
    [InlineData("Jackal Scout", "Vehicle", "Character")]
    [InlineData("Brood Neophytes", "Character", "Infantry")]
    [InlineData("Some Remix", "Bits", "Bits")]
    [InlineData("", "Infantry", "Infantry")]
    public void AKnownDataSheet_SettlesTheUnitType(string proxy, string answered, string expected)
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
    public void Prompt_LeavesTheFactionListToTheSchema_AndNamesTheKitsFolders()
    {
        string prompt = EnrichmentPrompt.Build(s_request with { Folder = "cinder_soldier_generic/Nettle/Grimy Remix Squad" });

        // Sixty names in the text cost 300 tokens and made gemma4:12b drop the Cutthroats proxy; the enum is enough.
        Assert.DoesNotContain("Storm Guard", prompt, StringComparison.Ordinal);
        Assert.Contains("Folder: cinder_soldier_generic/Nettle/Grimy Remix Squad", prompt, StringComparison.Ordinal);
        Assert.Contains("Folder names often name the faction", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void AnswerInACodeFence_IsStillRead()
    {
        // Some servers ignore the schema and wrap the JSON in Markdown.
        string answer = "```json\n{\"faction\":\"Dusk Guard\",\"unit_type\":\"\",\"proxy_for\":\"\",\"description\":\"\",\"tags\":[],\"nsfw\":false,\"confidence\":1}\n```";

        Assert.Equal("Dusk Guard", EnrichmentPrompt.ReadAnswer(answer, s_request).Faction);
    }
}
