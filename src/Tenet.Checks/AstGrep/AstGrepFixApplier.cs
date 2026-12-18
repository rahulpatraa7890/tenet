using System.Text;
using Tenet.Core.Checks;
using Tenet.Core.Processes;
using Tenet.Core.Results;

namespace Tenet.Checks.AstGrep;

/// <summary>
/// Applies a rule's fix to a snippet through ast-grep (SPEC.md §6, §7.19; FR-24): one <c>ast-grep scan</c> on standard
/// input, with Tenet's own config and the rule plus its <c>fix</c> as one line of JSON (DECISIONS P3-2 d), so nothing is
/// written to disk. Tenet computes the new text itself from each hit's <c>replacement</c> and byte range; ast-grep's own
/// update mode is never used. A replacement that starts inside an earlier one (a match nested in another) is left out,
/// as the earlier replacement already covers its code, and of several replacements of the same range only the first is
/// made. A snippet with a lone surrogate (no UTF-8 form) is refused before ast-grep starts. The time limit comes from
/// the <see cref="TimeoutProcessRunner"/> the caller wires in.
/// </summary>
public sealed class AstGrepFixApplier : IFixApplier
{
    private const string Stdin = "--stdin";

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private readonly IProcessRunner runner;
    private readonly AstGrepPaths paths;

    /// <summary>Uses the binary and config at <paramref name="paths"/>, both fully qualified paths from Tenet's install.</summary>
    public AstGrepFixApplier(IProcessRunner runner, AstGrepPaths paths)
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(paths);
        AstGrepCheckEngine.RequireFullyQualified(paths.Binary, nameof(paths));
        AstGrepCheckEngine.RequireFullyQualified(paths.Config, nameof(paths));
        this.runner = runner;
        this.paths = paths;
    }

    /// <inheritdoc />
    public async Task<Result<string>> ApplyToSnippetAsync(RuleCheck rule, string fix, string snippet, CancellationToken cancellationToken)
    {
        var replacements = await FindReplacementsAsync(rule, fix, snippet, cancellationToken).ConfigureAwait(false);
        return replacements.IsSuccess
            ? Result<string>.Success(Apply(Utf8.GetBytes(snippet), replacements.Value))
            : Result<string>.Failure(replacements.Error);
    }

    /// <inheritdoc />
    public async Task<Result<IReadOnlyList<FixReplacement>>> FindReplacementsAsync(RuleCheck rule, string fix, string snippet, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(rule);
        ArgumentNullException.ThrowIfNull(fix);
        ArgumentNullException.ThrowIfNull(snippet);
        if (HasLoneSurrogate(snippet))
        {
            return Result<IReadOnlyList<FixReplacement>>.Failure(new Error(ErrorCode.CheckEngineFailed, "The code to fix is not valid Unicode text: it cannot be written as UTF-8."));
        }

        if (Utf8.GetByteCount(snippet) > ICheckEngine.MaxSnippetBytes)
        {
            return Result<IReadOnlyList<FixReplacement>>.Failure(new Error(
                ErrorCode.CheckEngineFailed, FormattableString.Invariant($"The code to fix is larger than {ICheckEngine.MaxSnippetBytes} bytes.")));
        }

        // One rule with its fix in one run: the whole command line must fit the budget (DECISIONS P3-2 h).
        string[] arguments = [.. AstGrepScan.Arguments(paths.Config, AstGrepInlineRules.Line(rule, fix)), Stdin];
        if (AstGrepCommandLine.Length(paths.Binary, arguments) > AstGrepCommandLine.Budget)
        {
            return Result<IReadOnlyList<FixReplacement>>.Failure(new Error(
                ErrorCode.RuleInvalid,
                FormattableString.Invariant($"Rule '{rule.RuleId}' with its fix is too large to pass to ast-grep: at most {AstGrepCommandLine.Budget} characters in all.")));
        }

        var input = Utf8.GetBytes(snippet);
        var request = new ProcessRequest(paths.Binary, arguments, AstGrepScan.MaxOutputBytes, StandardInput: input);
        return await AstGrepScan.RunAsync(
            runner, request, output => AstGrepReplacementAdapter.Read(output, rule.RuleId, input), cancellationToken).ConfigureAwait(false);
    }

    private static string Apply(byte[] input, IReadOnlyList<FixReplacement> replacements)
    {
        var result = new StringBuilder(input.Length);
        var copied = 0;
        var ranges = replacements.OrderBy(item => item.Start).ThenByDescending(item => item.End).DistinctBy(item => (item.Start, item.End));
        foreach (var replacement in ranges)
        {
            if (replacement.Start < copied)
            {
                continue;
            }

            result.Append(Utf8.GetString(input, copied, replacement.Start - copied)).Append(replacement.Text);
            copied = replacement.End;
        }

        return result.Append(Utf8.GetString(input, copied, input.Length - copied)).ToString();
    }

    // A surrogate that is not half of a pair has no UTF-8 form, so the strict encoder would throw on it.
    private static bool HasLoneSurrogate(string text)
    {
        for (var index = 0; index < text.Length; index++)
        {
            if (char.IsHighSurrogate(text[index]) && index + 1 < text.Length && char.IsLowSurrogate(text[index + 1]))
            {
                index++;
            }
            else if (char.IsSurrogate(text[index]))
            {
                return true;
            }
        }

        return false;
    }
}
