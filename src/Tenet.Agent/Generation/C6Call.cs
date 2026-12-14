using Microsoft.Extensions.AI;
using Tenet.Agent.Llm;
using Tenet.Core.Checks;
using Tenet.Core.Redaction;

namespace Tenet.Agent.Generation;

/// <summary>
/// Call C6, "examples for a stated rule" (SPEC.md §7.17 step 2, §9; DECISIONS P3-11 d): strong tier, effort medium, at
/// most 2,048 output tokens. Its output is valid when the language is a canonical ast-grep name, the globs pass the
/// rules of a rule file (SPEC.md §5.3, through <see cref="ICandidateRuleParser"/>), there are at most five examples of
/// each kind, each not blank and within the example limits on its redacted text, and, with the developer's examples,
/// at least one of each kind (R-LLM-2).
/// </summary>
public static class C6Call
{
    /// <summary>The call id, also the prompt file's name.</summary>
    public const string CallId = "C6";

    private const int MaxOutputTokens = 2048;

    // Fixed fields every parser accepts, so that checking C6's globs checks only the globs (and the language).
    private const string FieldsRuleId = "words-examples";
    private const string FieldsText = "x";
    private const string FieldsRule = "pattern: x";

    /// <summary>
    /// The call for a request where the developer gave <paramref name="developerInvalid"/> invalid and
    /// <paramref name="developerValid"/> valid examples.
    /// </summary>
    public static LlmCall<C6Output> For(
        int developerInvalid, int developerValid, int maxLines, ICandidateRuleParser parser, IRedactor redactor)
    {
        ArgumentNullException.ThrowIfNull(parser);
        ArgumentNullException.ThrowIfNull(redactor);
        return new LlmCall<C6Output>(
            CallId,
            LlmTier.Strong,
            MaxOutputTokens,
            ReasoningEffort.Medium,
            C6OutputJsonContext.Default.C6Output,
            output => IsValid(output, developerInvalid, developerValid, maxLines, parser, redactor),
            EmptyReplyFails: true);
    }

    /// <summary>True when the output passes every rule of the call (see the class summary).</summary>
    public static bool IsValid(
        C6Output output, int developerInvalid, int developerValid, int maxLines, ICandidateRuleParser parser, IRedactor redactor)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(parser);
        ArgumentNullException.ThrowIfNull(redactor);
        if (output is not { Language: not null, FilesGlobs: not null, Invalid: not null, Valid: not null }
            || output.FilesGlobs.Any(glob => glob is null))
        {
            return false;
        }

        return Snippets(output.Invalid, maxLines, redactor)
            && Snippets(output.Valid, maxLines, redactor)
            && output.Invalid.Count + developerInvalid > 0
            && output.Valid.Count + developerValid > 0
            && IsValidScope(output.Language, [.. output.FilesGlobs.Select(glob => redactor.Redact(glob).Value)], parser);
    }

    /// <summary>
    /// True when <paramref name="language"/> is a canonical ast-grep name and the already redacted
    /// <paramref name="redactedGlobs"/> pass the rules of a rule file (SPEC.md §5.3); also used for the confirmed values
    /// (DECISIONS P3-11 t).
    /// </summary>
    public static bool IsValidScope(string language, IReadOnlyList<string> redactedGlobs, ICandidateRuleParser parser)
    {
        ArgumentNullException.ThrowIfNull(language);
        ArgumentNullException.ThrowIfNull(redactedGlobs);
        ArgumentNullException.ThrowIfNull(parser);
        return AstGrepLanguages.Names.Contains(language, StringComparer.Ordinal)
            && parser.Parse(new CandidateRuleText(FieldsRuleId, FieldsText, FieldsText, language, redactedGlobs, FieldsRule, FieldsText)).IsSuccess;
    }

    private static bool Snippets(IReadOnlyList<string> snippets, int maxLines, IRedactor redactor) =>
        snippets.Count <= WordsExampleLimits.MaxPerKind
        && snippets.All(snippet => snippet is not null && WordsExampleLimits.Fits(redactor.Redact(snippet).Value, maxLines));
}
