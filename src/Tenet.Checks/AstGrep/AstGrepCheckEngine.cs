using System.Text;
using Tenet.Core.Checks;
using Tenet.Core.Domain;
using Tenet.Core.Processes;
using Tenet.Core.Results;

namespace Tenet.Checks.AstGrep;

/// <summary>
/// The ast-grep check engine (SPEC.md §6, §7.8, §7.13; DECISIONS P3-2). One ast-grep process per call runs every rule
/// (R-PERF-3), always with Tenet's own config, so a repository's <c>sgconfig.yml</c>, rule, utility and language
/// folders are never read. The time limit comes from the <see cref="TimeoutProcessRunner"/> the caller wires in.
/// </summary>
public sealed class AstGrepCheckEngine : ICheckEngine
{
    // R-SEC-16, DECISIONS P3-2 (c).
    private const int MaxOutputBytes = 16 * 1024 * 1024;
    private const int MaxSnippetBytes = 1024 * 1024;

    // ast-grep's exit code when it cannot parse a rule.
    private const int RuleParseExitCode = 8;
    private const string ErrorLinePrefix = "ERROR:";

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
        if (repoRelativeFiles.Any(Path.IsPathRooted))
        {
            throw new ArgumentException("Files must be relative to the repository root.", nameof(repoRelativeFiles));
        }

        if (rules.Count == 0 || repoRelativeFiles.Count == 0)
        {
            return Result<IReadOnlyList<Hit>>.Success([]);
        }

        // The paths follow "--", so a file named like an option is still a file.
        var request = new ProcessRequest(
            paths.Binary,
            [.. ScanArguments(rules), "--", .. repoRelativeFiles],
            MaxOutputBytes,
            WorkingDirectory: repoRoot);
        return await ScanAsync(request, fromSnippet: false, cancellationToken).ConfigureAwait(false);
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
            return Result<IReadOnlyList<Hit>>.Failure(new Error(
                ErrorCode.CheckEngineFailed,
                FormattableString.Invariant($"The code to check is larger than {MaxSnippetBytes} bytes.")));
        }

        return await ScanSnippetAsync(rules, Utf8.GetBytes(snippet), cancellationToken).ConfigureAwait(false);
    }

    private Task<Result<IReadOnlyList<Hit>>> ScanSnippetAsync(IReadOnlyList<RuleCheck> rules, byte[] snippet, CancellationToken cancellationToken)
    {
        var request = new ProcessRequest(paths.Binary, [.. ScanArguments(rules), "--stdin"], MaxOutputBytes, StandardInput: snippet);
        return ScanAsync(request, fromSnippet: true, cancellationToken);
    }

    private string[] ScanArguments(IReadOnlyList<RuleCheck> rules) =>
        ["scan", "--config", paths.Config, "--inline-rules", AstGrepInlineRules.Build(rules), "--json=stream"];

    private async Task<Result<IReadOnlyList<Hit>>> ScanAsync(ProcessRequest request, bool fromSnippet, CancellationToken cancellationToken)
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

        return AstGrepHitAdapter.Read(output.StandardOutput, fromSnippet);
    }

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
