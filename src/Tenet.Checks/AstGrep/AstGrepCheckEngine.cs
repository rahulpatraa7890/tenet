using System.Text;
using Tenet.Core.Checks;
using Tenet.Core.Domain;
using Tenet.Core.Processes;
using Tenet.Core.Results;

namespace Tenet.Checks.AstGrep;

/// <summary>
/// The ast-grep check engine (SPEC.md §6, §7.8, §7.13; DECISIONS P3-2). One ast-grep process per call runs every rule
/// (R-PERF-3), unless the command line would pass the limit of <see cref="AstGrepCommandLine"/>; then the rules and
/// files are batched and the hits merged. A snippet runs once per rule language, since ast-grep parses standard input
/// in the first rule's language only (DECISIONS P3-2 j). ast-grep always runs with Tenet's own config, so a
/// repository's <c>sgconfig.yml</c>, rule, utility and language folders are never read. The time limit comes from the
/// <see cref="TimeoutProcessRunner"/> the caller wires in and applies to each ast-grep run, so a snippet with rules in
/// N languages can take up to N times that limit; a hook-time caller must budget for that or give the whole call one
/// overall limit. Every result is sorted by file, line and rule id.
/// </summary>
public sealed class AstGrepCheckEngine : ICheckEngine
{
    // R-SEC-16, DECISIONS P3-2 (c).
    private const int MaxOutputBytes = 16 * 1024 * 1024;
    private const int MaxSnippetBytes = ICheckEngine.MaxSnippetBytes;

    // ast-grep's exit code when it cannot parse a rule.
    private const int RuleParseExitCode = 8;
    private const string ErrorLinePrefix = "ERROR:";
    private const string EndOfOptions = "--";
    private const string Stdin = "--stdin";

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private readonly IProcessRunner runner;
    private readonly AstGrepPaths paths;

    /// <summary>Uses the binary and config at <paramref name="paths"/>, both fully qualified paths from Tenet's install.</summary>
    public AstGrepCheckEngine(IProcessRunner runner, AstGrepPaths paths)
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(paths);
        RequireFullyQualified(paths.Binary, nameof(paths));
        RequireFullyQualified(paths.Config, nameof(paths));
        this.runner = runner;
        this.paths = paths;
    }

    /// <inheritdoc />
    public string Name => "ast-grep";

    /// <inheritdoc />
    public async Task<Result> ValidateAsync(RuleCheck rule, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(rule);
        var result = await ScanSnippetAsync([rule], [], cancellationToken).ConfigureAwait(false);
        return result.IsSuccess ? Result.Success() : Result.Failure(result.Error);
    }

    /// <inheritdoc />
    public async Task<Result<IReadOnlyList<Hit>>> RunAsync(
        IReadOnlyList<RuleCheck> rules,
        string repoRoot,
        IReadOnlyList<string> repoRelativeFiles,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(repoRelativeFiles);
        RequireFullyQualified(repoRoot, nameof(repoRoot));
        if (repoRelativeFiles.FirstOrDefault(file => !RepoRelativePath.IsCanonical(file)) is { } refused)
        {
            return Failure(ErrorCode.CheckEngineFailed, $"'{refused}' is not a plain path inside the repository; nothing was checked.");
        }

        if (rules.Count == 0 || repoRelativeFiles.Count == 0)
        {
            return Result<IReadOnlyList<Hit>>.Success([]);
        }

        var lines = RuleLines(rules);
        if (!lines.IsSuccess)
        {
            return Result<IReadOnlyList<Hit>>.Failure(lines.Error);
        }

        var hits = new List<Hit>();
        foreach (var ruleGroup in Groups(lines.Value, [EndOfOptions, .. repoRelativeFiles]))
        {
            var fixedLength = AstGrepCommandLine.Length(paths.Binary, [.. ScanArguments(ruleGroup), EndOfOptions]);
            var batches = AstGrepCommandLine.FileBatches(fixedLength, repoRelativeFiles);
            if (!batches.IsSuccess)
            {
                return Result<IReadOnlyList<Hit>>.Failure(batches.Error);
            }

            foreach (var files in batches.Value)
            {
                // The paths follow "--", so a file named like an option is still a file.
                var request = new ProcessRequest(
                    paths.Binary,
                    [.. ScanArguments(ruleGroup), EndOfOptions, .. files],
                    MaxOutputBytes,
                    WorkingDirectory: repoRoot);
                var run = await ScanAsync(request, output => AstGrepHitAdapter.ReadFiles(output, files, OperatingSystem.IsWindows()), cancellationToken)
                    .ConfigureAwait(false);
                if (!run.IsSuccess)
                {
                    return run;
                }

                hits.AddRange(run.Value);
            }
        }

        return Sorted(hits);
    }

    /// <inheritdoc />
    public async Task<Result<IReadOnlyList<Hit>>> RunOnSnippetAsync(
        IReadOnlyList<RuleCheck> rules,
        string snippet,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(snippet);
        if (rules.Count == 0)
        {
            return Result<IReadOnlyList<Hit>>.Success([]);
        }

        if (Utf8.GetByteCount(snippet) > MaxSnippetBytes)
        {
            return Failure(ErrorCode.CheckEngineFailed, FormattableString.Invariant($"The code to check is larger than {MaxSnippetBytes} bytes."));
        }

        return await ScanSnippetAsync(rules, Utf8.GetBytes(snippet), cancellationToken).ConfigureAwait(false);
    }

    private async Task<Result<IReadOnlyList<Hit>>> ScanSnippetAsync(IReadOnlyList<RuleCheck> rules, byte[] snippet, CancellationToken cancellationToken)
    {
        var lines = RuleLines(rules);
        if (!lines.IsSuccess)
        {
            return Result<IReadOnlyList<Hit>>.Failure(lines.Error);
        }

        var hits = new List<Hit>();
        foreach (var languageLines in LanguageGroups(rules, lines.Value))
        {
            foreach (var ruleGroup in Groups(languageLines, [Stdin]))
            {
                var request = new ProcessRequest(paths.Binary, [.. ScanArguments(ruleGroup), Stdin], MaxOutputBytes, StandardInput: snippet);
                var run = await ScanAsync(request, AstGrepHitAdapter.ReadSnippet, cancellationToken).ConfigureAwait(false);
                if (!run.IsSuccess)
                {
                    return run;
                }

                hits.AddRange(run.Value);
            }
        }

        return Sorted(hits);
    }

    // ast-grep parses standard input in the first rule's language only, so a snippet runs once per language
    // (DECISIONS P3-2 j): languages in ordinal order, rules in their given order within each.
    private static IEnumerable<IReadOnlyList<string>> LanguageGroups(IReadOnlyList<RuleCheck> rules, IReadOnlyList<string> ruleLines) =>
        rules.Zip(ruleLines, (rule, line) => (rule.Language, Line: line))
            .GroupBy(pair => pair.Language, StringComparer.Ordinal)
            .OrderBy(group => group.Key, StringComparer.Ordinal)
            .Select(group => (IReadOnlyList<string>)[.. group.Select(pair => pair.Line)]);

    // Each rule as one line of JSON; a rule too large to pass even on its own is the rule's fault (DECISIONS P3-2 h).
    private static Result<IReadOnlyList<string>> RuleLines(IReadOnlyList<RuleCheck> rules)
    {
        var lines = rules.Select(AstGrepInlineRules.Line).ToList();
        if (AstGrepCommandLine.TooLargeRule(lines) is { } index)
        {
            return Result<IReadOnlyList<string>>.Failure(new Error(
                ErrorCode.RuleInvalid,
                FormattableString.Invariant(
                    $"Rule '{rules[index].RuleId}' is too large to pass to ast-grep: {AstGrepCommandLine.Length(lines[index])} characters, at most {AstGrepCommandLine.RuleGroupBudget}.")));
        }

        return Result<IReadOnlyList<string>>.Success(lines);
    }

    // All rules in one group when the whole command line fits; otherwise groups within the rule budget.
    private IReadOnlyList<string> Groups(IReadOnlyList<string> ruleLines, IEnumerable<string> tail)
    {
        var all = AstGrepInlineRules.Join(ruleLines);
        return AstGrepCommandLine.Length(paths.Binary, [.. ScanArguments(all), .. tail]) <= AstGrepCommandLine.Budget
            ? [all]
            : AstGrepCommandLine.RuleGroups(ruleLines);
    }

    private string[] ScanArguments(string inlineRules) =>
        ["scan", "--config", paths.Config, "--inline-rules", inlineRules, "--json=stream"];

    private async Task<Result<IReadOnlyList<Hit>>> ScanAsync(
        ProcessRequest request,
        Func<string, Result<IReadOnlyList<Hit>>> readHits,
        CancellationToken cancellationToken)
    {
        var run = await runner.RunAsync(request, cancellationToken).ConfigureAwait(false);
        if (!run.IsSuccess)
        {
            return Result<IReadOnlyList<Hit>>.Failure(run.Error);
        }

        var output = run.Value;
        if (output.ExitCode == RuleParseExitCode)
        {
            return Failure(ErrorCode.RuleInvalid, FirstLine(output.StandardError) ?? "ast-grep did not accept a rule.");
        }

        if (output.ExitCode != 0)
        {
            return Failure(
                ErrorCode.CheckEngineFailed,
                FormattableString.Invariant($"ast-grep failed with exit code {output.ExitCode}: {FirstLine(output.StandardError) ?? "no message"}"));
        }

        // A file ast-grep could not read is reported on stderr while it still exits 0: that run did not check everything.
        if (ErrorLine(output.StandardError) is { } errorLine)
        {
            return Failure(ErrorCode.CheckEngineFailed, $"ast-grep could not check everything: {errorLine}");
        }

        return readHits(output.StandardOutput);
    }

    private static Result<IReadOnlyList<Hit>> Sorted(IEnumerable<Hit> hits) =>
        Result<IReadOnlyList<Hit>>.Success([
            .. hits.OrderBy(hit => hit.File, StringComparer.Ordinal)
                .ThenBy(hit => hit.Line)
                .ThenBy(hit => hit.RuleId, StringComparer.Ordinal),
        ]);

    private static Result<IReadOnlyList<Hit>> Failure(ErrorCode code, string message) =>
        Result<IReadOnlyList<Hit>>.Failure(new Error(code, message));

    private static string? FirstLine(string text) =>
        Lines(text).FirstOrDefault();

    private static string? ErrorLine(string text) =>
        Lines(text).FirstOrDefault(line => line.StartsWith(ErrorLinePrefix, StringComparison.Ordinal));

    private static IEnumerable<string> Lines(string text) =>
        text.Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0);

    private static void RequireFullyQualified(string path, string parameterName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path, parameterName);
        if (!Path.IsPathFullyQualified(path))
        {
            throw new ArgumentException($"'{path}' is not a fully qualified path.", parameterName);
        }
    }
}
