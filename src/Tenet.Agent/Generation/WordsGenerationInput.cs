using System.Globalization;
using Tenet.Agent.Llm;
using Tenet.Core.Domain;
using Tenet.Core.Generation;
using Tenet.Core.Redaction;
using Tenet.Core.Storage;

namespace Tenet.Agent.Generation;

/// <summary>
/// The data sections of C3 and C4 for a rule stated in words (SPEC.md §7.17 step 4, §9; DECISIONS P3-11 o): the
/// confirmed language, the statement, then every confirmed example as <c>invalid_n</c> or <c>valid_n</c>, numbered from
/// 1 within its kind in the confirmed order. The examples are already redacted and within their limits, so each is sent
/// whole and every one is shown to the model.
/// </summary>
internal static class WordsGenerationInput
{
    /// <summary>The sections the same for every call of one rule.</summary>
    public static IReadOnlyList<PromptSection> Sections(Redacted<string> statement, WordsExamples confirmed, IRedactor redactor) =>
    [
        new("language", redactor.Redact(confirmed.Language)),
        new("statement", statement),
        .. Labelled(confirmed).Select(example => new PromptSection(example.Label, example.Example.Code)),
    ];

    /// <summary>The examples the validation ladder runs, under the labels the model saw.</summary>
    public static IReadOnlyList<RuleExample> Examples(WordsExamples confirmed) =>
    [
        .. Labelled(confirmed).Select(example => new RuleExample(
            example.Label, example.Example.Code.Value, example.Example.Kind == CandidateExampleKind.Invalid, Shown: true)),
    ];

    private static IEnumerable<(string Label, NewCandidateExample Example)> Labelled(WordsExamples confirmed)
    {
        var invalid = 0;
        var valid = 0;
        foreach (var example in confirmed.Examples.Where(example => example.Kind == CandidateExampleKind.Invalid))
        {
            yield return (Label("invalid", ++invalid), example);
        }

        foreach (var example in confirmed.Examples.Where(example => example.Kind == CandidateExampleKind.Valid))
        {
            yield return (Label("valid", ++valid), example);
        }
    }

    private static string Label(string kind, int number) => kind + "_" + number.ToString(CultureInfo.InvariantCulture);
}
