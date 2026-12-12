using System.Globalization;
using Tenet.Agent.Llm;
using Tenet.Core.Domain;
using Tenet.Core.Redaction;

namespace Tenet.Agent.Generation;

/// <summary>
/// The data sections of C3 and C4 (SPEC.md §9; DECISIONS P3-5 d): the cluster's language and rule statement, then for at
/// most <see cref="MaxCorrectionsSent"/> of its corrections, oldest first, a chat correction's C1 statement, its
/// <c>before</c> and its <c>after</c> (left out when null), each cut as for C1 (DECISIONS P2-14), with no file path.
/// C4 also gets C3's output and, on a retry, Tenet's reason for the last failure. Labels are numbered by the
/// correction's place in the cluster, so a failure reason names the example the model saw. Every text is redacted
/// (R-SEC-1); stored text is redacted already, and redacted again here so only Redacted text reaches a request.
/// </summary>
internal static class RuleGenerationInput
{
    /// <summary>The most corrections sent to C3 and C4; validation uses all of them.</summary>
    public const int MaxCorrectionsSent = 10;

    /// <summary>The language and the cluster's statement: the part that is the same for every call of a cluster.</summary>
    public static IReadOnlyList<PromptSection> Cluster(Cluster cluster, IRedactor redactor) =>
    [
        new("language", redactor.Redact(cluster.Language)),
        new("cluster_statement", redactor.Redact(cluster.RuleStatement)),
    ];

    /// <summary>The sections of the first <see cref="MaxCorrectionsSent"/> corrections, cut.</summary>
    public static IReadOnlyList<PromptSection> Corrections(IReadOnlyList<Correction> corrections, int maxLines, IRedactor redactor)
    {
        var sections = new List<PromptSection>();
        foreach (var (correction, index) in corrections.Take(MaxCorrectionsSent).Select((correction, index) => (correction, index)))
        {
            if (correction.Source == CorrectionSource.Chat && correction.RuleStatement is { } statement)
            {
                sections.Add(new(Label("statement", index), redactor.Redact(statement)));
            }

            sections.Add(new(Label("before", index), Cut(correction.Before, maxLines, redactor)));
            if (correction.After is { } after)
            {
                sections.Add(new(Label("after", index), Cut(after, maxLines, redactor)));
            }
        }

        return sections;
    }

    /// <summary>C3's output, as C4 sees it.</summary>
    public static IReadOnlyList<PromptSection> Inferred(StoredFields fields, IRedactor redactor) =>
    [
        new("rule_id", redactor.Redact(fields.RuleId)),
        new("summary", fields.Summary),
        new("rationale", fields.Rationale),
        new("files", redactor.Redact(string.Join('\n', fields.Files.Select(file => file.Value)))),
        new("message", fields.Message),
    ];

    /// <summary>
    /// Tenet's own reason for the failed attempt <paramref name="attempt"/>. The attempt number makes each retry's input
    /// differ, so a retry is never answered from the result cache with the answer that just failed (SPEC.md §9.1 item 2).
    /// </summary>
    public static PromptSection Failure(int attempt, string reason, IRedactor redactor) =>
        new("failure", redactor.Redact("Attempt " + attempt.ToString(CultureInfo.InvariantCulture) + " failed: " + reason));

    // The whole text is redacted before it is cut, so a secret that straddles the cut is never sent in part; the cut text
    // is redacted again to get a Redacted value (R-SEC-1).
    private static Redacted<string> Cut(string text, int maxLines, IRedactor redactor) =>
        redactor.Redact(SnippetCut.Cut(redactor.Redact(text).Value, maxLines));

    /// <summary>The label of correction <paramref name="index"/> (0-based): <c>before_1</c> for the first.</summary>
    public static string Label(string kind, int index) => kind + "_" + (index + 1).ToString(CultureInfo.InvariantCulture);
}
