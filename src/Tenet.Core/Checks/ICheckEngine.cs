using Tenet.Core.Domain;
using Tenet.Core.Results;

namespace Tenet.Core.Checks;

/// <summary>
/// A tool that runs rules on code (SPEC.md §6, §7.8; Strategy). A rule the engine rejects is
/// <see cref="ErrorCode.RuleInvalid"/>; any other engine failure is <see cref="ErrorCode.CheckEngineFailed"/>, or the
/// process runner's own failure (timeout, start failure, too much output), handled by SPEC.md §4.
/// </summary>
public interface ICheckEngine
{
    /// <summary>The engine's name, as rule files write it in <c>check.engine</c>.</summary>
    string Name { get; }

    /// <summary>Checks that the engine accepts the rule.</summary>
    Task<Result> ValidateAsync(RuleCheck rule, CancellationToken cancellationToken);

    /// <summary>
    /// Runs all <paramref name="rules"/> on the files, in one run; each rule only on the files its globs match. Files
    /// are repo-relative; hits have 1-based lines and repo-relative paths with forward slashes. No rules or no files
    /// give no hits.
    /// </summary>
    Task<Result<IReadOnlyList<Hit>>> RunAsync(
        IReadOnlyList<RuleCheck> rules,
        string repoRoot,
        IReadOnlyList<string> repoRelativeFiles,
        CancellationToken cancellationToken);

    /// <summary>
    /// Runs all <paramref name="rules"/> on a piece of code, each in its own language, ignoring their file globs; hits
    /// have an empty file. An engine may need several runs for this (ast-grep: one per language, each under its own
    /// time limit, so up to N times the limit for N languages); a hook-time caller must budget for that or give the
    /// whole call one overall limit.
    /// </summary>
    Task<Result<IReadOnlyList<Hit>>> RunOnSnippetAsync(IReadOnlyList<RuleCheck> rules, string snippet, CancellationToken cancellationToken);

    /// <summary>
    /// The largest snippet, in UTF-8 bytes, that <see cref="RunOnSnippetAsync"/> accepts (DECISIONS P3-2 c); a larger one
    /// is CheckEngineFailed. Rule generation leaves larger examples out of validation (DECISIONS P3-5 h).
    /// </summary>
    const int MaxSnippetBytes = 1024 * 1024;
}
