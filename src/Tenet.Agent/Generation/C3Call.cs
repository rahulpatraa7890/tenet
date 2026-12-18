using Microsoft.Extensions.AI;
using Tenet.Agent.Llm;
using Tenet.Core.Checks;
using Tenet.Core.Redaction;

namespace Tenet.Agent.Generation;

/// <summary>
/// Call C3, "infer the rule" (SPEC.md §7.5, §9; DECISIONS P3-5 e, f): strong tier, effort medium, at most 1,024 output
/// tokens. Its output is valid when the redacted fields pass the field rules of a rule file (SPEC.md §5.3, through
/// <see cref="ICandidateRuleParser"/>) and its language is the cluster's (R-LLM-2).
/// </summary>
public static class C3Call
{
    /// <summary>The call id, also the prompt file's name.</summary>
    public const string CallId = "C3";

    private const int MaxOutputTokens = 1024;

    // A fixed rule object that every parser accepts, so that checking C3's output checks only C3's own fields.
    private const string FieldsOnlyRule = "pattern: x";

    /// <summary>The call for a cluster of <paramref name="clusterLanguage"/>.</summary>
    public static LlmCall<C3Output> For(string clusterLanguage, ICandidateRuleParser parser, IRedactor redactor)
    {
        ArgumentNullException.ThrowIfNull(clusterLanguage);
        ArgumentNullException.ThrowIfNull(parser);
        ArgumentNullException.ThrowIfNull(redactor);
        return new LlmCall<C3Output>(
            CallId,
            LlmTier.Strong,
            MaxOutputTokens,
            ReasoningEffort.Medium,
            C3OutputJsonContext.Default.C3Output,
            output => IsValid(output, clusterLanguage, parser, redactor),
            EmptyReplyFails: true);
    }

    /// <summary>
    /// The words variant (DECISIONS P3-11 e): C3's language and globs are not checked; the confirmed
    /// <paramref name="language"/> and <paramref name="files"/> take their place.
    /// </summary>
    public static LlmCall<C3Output> ForWords(string language, IReadOnlyList<Redacted<string>> files, ICandidateRuleParser parser, IRedactor redactor)
    {
        ArgumentNullException.ThrowIfNull(language);
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(parser);
        ArgumentNullException.ThrowIfNull(redactor);
        return new LlmCall<C3Output>(
            CallId,
            LlmTier.Strong,
            MaxOutputTokens,
            ReasoningEffort.Medium,
            C3OutputJsonContext.Default.C3Output,
            output => output is { Id: not null, Summary: not null, Rationale: not null, Message: not null }
                && parser.Parse(StoredFields.OfWords(output, language, files, redactor).Candidate(FieldsOnlyRule)).IsSuccess,
            EmptyReplyFails: true);
    }

    /// <summary>
    /// True when every field is present, the language is <paramref name="clusterLanguage"/>, and the fields as stored
    /// (redacted) pass the field rules of SPEC.md §5.3.
    /// </summary>
    public static bool IsValid(C3Output output, string clusterLanguage, ICandidateRuleParser parser, IRedactor redactor)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(parser);
        ArgumentNullException.ThrowIfNull(redactor);
        return output is { Id: not null, Summary: not null, Rationale: not null, Language: not null, FilesGlobs: not null, Message: not null }
            && output.FilesGlobs.All(glob => glob is not null)
            && string.Equals(output.Language, clusterLanguage, StringComparison.Ordinal)
            && parser.Parse(StoredFields.Of(output, redactor).Candidate(FieldsOnlyRule)).IsSuccess;
    }
}
