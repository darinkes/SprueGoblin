using System.Globalization;
using SprueGoblin.Core.Catalog;

namespace SprueGoblin.Core.Enrichment;

/// <summary>What the AI was asked about a kit and what it answered, as text to paste into a problem report.</summary>
public static class AiExchange
{
    /// <summary>
    /// English in every language, like the log, so a report reads the same from any user. Null for an answer from
    /// before the questions were kept.
    /// </summary>
    public static string? ReportText(StoredEnrichment stored)
    {
        if (stored.Question is null)
        {
            return null;
        }

        string answered = stored.CreatedAt.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        return $"Model: {stored.Model} ({stored.Provider}), question version {stored.PromptVersion}, answered {answered} UTC\n\n"
            + $"Question:\n{stored.Question}\n\n"
            + $"Answer:\n{stored.Enrichment.AnswerText ?? "(not kept)"}";
    }
}
