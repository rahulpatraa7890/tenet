using Tenet.Core.Results;

namespace Tenet.Core.Checks;

/// <summary>
/// Applies a rule's fix through the check engine (SPEC.md §6, §7.19; FR-24). The engine finds the rule's hits and gives
/// each hit's concrete replacement and range; Tenet computes the new text itself and never lets the engine write a file.
/// <c>tenet fix</c> (T4.15) applies fixes to files from the replacements this gives for the file's text.
/// </summary>
public interface IFixApplier
{
    /// <summary>
    /// <paramref name="snippet"/> with <paramref name="fix"/> (an ast-grep <c>fix</c> template, plain text) applied to
    /// every hit of <paramref name="rule"/>, in the rule's language. Hits that overlap an earlier one (a match inside
    /// another match) are left as they are; with no hit the snippet comes back unchanged. A rule or fix the engine
    /// rejects is <see cref="ErrorCode.RuleInvalid"/>; any other engine failure is <see cref="ErrorCode.CheckEngineFailed"/>
    /// or the process runner's own failure.
    /// </summary>
    Task<Result<string>> ApplyToSnippetAsync(RuleCheck rule, string fix, string snippet, CancellationToken cancellationToken);

    /// <summary>
    /// The concrete replacements of <paramref name="fix"/> for every hit of <paramref name="rule"/> in
    /// <paramref name="snippet"/>, each with its UTF-8 byte range, in the engine's order, from the same single run and with
    /// the same failures as <see cref="ApplyToSnippetAsync"/>. <c>tenet fix</c> splices only the replacements of the hits it
    /// selected (SPEC.md §7.19 step 5; DECISIONS W4-f T4.15-4).
    /// </summary>
    Task<Result<IReadOnlyList<FixReplacement>>> FindReplacementsAsync(RuleCheck rule, string fix, string snippet, CancellationToken cancellationToken);
}
