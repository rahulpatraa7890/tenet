using Tenet.Core.Checks;
using Tenet.Core.Domain;
using Tenet.Core.Handoff;
using Tenet.Core.Redaction;
using Tenet.Core.Repository;
using Tenet.Core.Results;

namespace Tenet.Handoff.AgentsBlock;

/// <summary>
/// Writes the managed block of <c>AGENTS.md</c> at the repository root from the rule files (SPEC.md §5.5, DECISIONS
/// P3-10). The rule files are loaded first: when the folder fails as a whole, AGENTS.md is not read or written. AGENTS.md
/// is read with the 4 MiB limit of SPEC.md §7.11 and written as a whole file through <see cref="IGuardedFiles"/> (§5.7),
/// keeping its line break (CRLF when it has one, else LF) and all text outside the block.
/// </summary>
public sealed class AgentsBlockWriter(string repositoryRoot, IRuleFileStore ruleFiles, IGuardedFiles files, IRedactor redactor)
    : IAgentsBlockWriter
{
    /// <summary>The read limit for AGENTS.md (SPEC.md §7.11, R-SEC-16).</summary>
    public const int MaxFileBytes = 4 * 1024 * 1024;

    private const string FileName = "AGENTS.md";

    /// <inheritdoc />
    public Task<Result<AgentsBlockWrite>> UpdateAsync(CancellationToken cancellationToken) => WriteAsync(install: false, cancellationToken);

    /// <inheritdoc />
    public Task<Result<AgentsBlockWrite>> InstallAsync(CancellationToken cancellationToken) => WriteAsync(install: true, cancellationToken);

    private async Task<Result<AgentsBlockWrite>> WriteAsync(bool install, CancellationToken cancellationToken)
    {
        var loaded = await ruleFiles.LoadAllAsync(cancellationToken).ConfigureAwait(false);
        if (!loaded.IsSuccess)
        {
            return Result<AgentsBlockWrite>.Failure(loaded.Error);
        }

        var outcome = Apply(loaded.Value.Rules, install);
        return outcome.IsSuccess
            ? Result<AgentsBlockWrite>.Success(new AgentsBlockWrite(outcome.Value, loaded.Value.Failures.Count))
            : Result<AgentsBlockWrite>.Failure(outcome.Error);
    }

    private Result<AgentsBlockOutcome> Apply(IReadOnlyList<RuleFile> rules, bool install)
    {
        var path = Path.Combine(repositoryRoot, FileName);
        var read = files.ReadText(repositoryRoot, path, MaxFileBytes);
        if (!read.IsSuccess)
        {
            return Result<AgentsBlockOutcome>.Failure(read.Error);
        }

        var existing = read.Value;
        if (existing is null && !install)
        {
            return Result<AgentsBlockOutcome>.Success(AgentsBlockOutcome.NotInstalled);
        }

        var lineBreak = existing is not null && existing.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var block = AgentsBlockText.Render(Listed(rules), lineBreak);
        var replaced = existing is null ? Result<string?>.Success(null) : AgentsBlockText.Replace(existing, block);
        if (!replaced.IsSuccess)
        {
            return Result<AgentsBlockOutcome>.Failure(replaced.Error);
        }

        if (replaced.Value is { } updated)
        {
            return updated == existing
                ? Result<AgentsBlockOutcome>.Success(AgentsBlockOutcome.Unchanged)
                : Write(path, updated, AgentsBlockOutcome.Updated);
        }

        if (!install)
        {
            return Result<AgentsBlockOutcome>.Success(AgentsBlockOutcome.NotInstalled);
        }

        // No block yet: init creates the file or appends the block (Merge finds no marker, as Replace did).
        var merged = AgentsBlockText.Merge(existing, block, lineBreak);
        return merged.IsSuccess
            ? Write(path, merged.Value, existing is null ? AgentsBlockOutcome.Created : AgentsBlockOutcome.Added)
            : Result<AgentsBlockOutcome>.Failure(merged.Error);
    }

    private Result<AgentsBlockOutcome> Write(string path, string text, AgentsBlockOutcome outcome)
    {
        var written = files.WriteText(repositoryRoot, path, text, executable: false);
        return written.IsSuccess ? Result<AgentsBlockOutcome>.Success(outcome) : Result<AgentsBlockOutcome>.Failure(written.Error);
    }

    // SPEC.md §4.1: warn and block rules, by the mode in their files; R-CODE-12: ordinal by id; P3-10 (d): redacted.
    private List<AgentsBlockRule> Listed(IReadOnlyList<RuleFile> rules) =>
        rules.Where(rule => rule.Mode is RuleMode.Warn or RuleMode.Block)
            .OrderBy(rule => rule.Id, StringComparer.Ordinal)
            .Select(rule => new AgentsBlockRule(rule.Id, redactor.Redact(rule.Summary).Value))
            .ToList();
}
