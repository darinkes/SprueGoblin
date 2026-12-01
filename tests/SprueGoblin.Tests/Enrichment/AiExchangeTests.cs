using SprueGoblin.Core.Catalog;
using SprueGoblin.Core.Enrichment;

namespace SprueGoblin.Tests.Enrichment;

public sealed class AiExchangeTests
{
    private static readonly KitEnrichment s_answer = new("Dusk Guard", "Infantry", "", "Soldiers.", ["nettle"], IsNsfw: false, 0.5, []);

    [Fact]
    public void TheText_NamesTheModelAndVersion_ThenTheQuestionAndTheAnswer()
    {
        var stored = new StoredEnrichment(
            "built-in",
            "gemma-4-12B-it-Q4_0",
            new DateTimeOffset(2026, 12, 1, 15, 4, 0, TimeSpan.Zero),
            s_answer with { AnswerText = """{"faction":"Dusk Guard"}""" },
            PromptVersion: 2,
            Question: "Title: Pike goblins\n\nPictures:\n- Part 1, body.stl, from four sides (image/jpeg, 1200 bytes)");

        string? text = AiExchange.ReportText(stored);

        Assert.Equal(
            """
            Model: gemma-4-12B-it-Q4_0 (built-in), question version 2, answered 2026-12-01 15:04 UTC

            Question:
            Title: Pike goblins

            Pictures:
            - Part 1, body.stl, from four sides (image/jpeg, 1200 bytes)

            Answer:
            {"faction":"Dusk Guard"}
            """.ReplaceLineEndings("\n"),
            text);
    }

    [Fact]
    public void WithoutAQuestion_ThereIsNoText()
    {
        var stored = new StoredEnrichment("test", "model", DateTimeOffset.UnixEpoch, s_answer);

        Assert.Null(AiExchange.ReportText(stored));
    }
}
