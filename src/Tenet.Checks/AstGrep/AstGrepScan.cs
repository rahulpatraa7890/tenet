using Tenet.Core.Processes;
using Tenet.Core.Results;

namespace Tenet.Checks.AstGrep;

/// <summary>
/// Runs one <c>ast-grep scan</c> and maps its exit (DECISIONS P3-2 e): exit 8 is <see cref="ErrorCode.RuleInvalid"/>
/// with ast-grep's first stderr line; any other non-zero exit, or an <c>ERROR:</c> line on stderr with exit 0, is
/// <see cref="ErrorCode.CheckEngineFailed"/>; otherwise the output is read by the caller's adapter. Shared by the check
/// engine and the fix applier, so both treat ast-grep alike.
/// </summary>
internal static class AstGrepScan
{
    /// <summary>The most ast-grep standard output read for any run (R-SEC-16, DECISIONS P3-2 c).</summary>
    public const int MaxOutputBytes = 16 * 1024 * 1024;

    // ast-grep's exit code when it cannot parse a rule.
    private const int RuleParseExitCode = 8;
    private const string ErrorLinePrefix = "ERROR:";

    /// <summary>The scan arguments before the input: Tenet's own config, the inline rules, one JSON object per line.</summary>
    public static string[] Arguments(string config, string inlineRules) =>
        ["scan", "--config", config, "--inline-rules", inlineRules, "--json=stream"];

    /// <summary>Runs <paramref name="request"/> and reads its standard output with <paramref name="read"/>.</summary>
    public static async Task<Result<T>> RunAsync<T>(
        IProcessRunner runner,
        ProcessRequest request,
        Func<string, Result<T>> read,
        CancellationToken cancellationToken)
    {
        var run = await runner.RunAsync(request, cancellationToken).ConfigureAwait(false);
        if (!run.IsSuccess)
        {
            return Result<T>.Failure(run.Error);
        }

        var output = run.Value;
        if (output.ExitCode == RuleParseExitCode)
        {
            return Result<T>.Failure(new Error(ErrorCode.RuleInvalid, FirstLine(output.StandardError) ?? "ast-grep did not accept a rule."));
        }

        if (output.ExitCode != 0)
        {
            return Result<T>.Failure(new Error(
                ErrorCode.CheckEngineFailed,
                FormattableString.Invariant($"ast-grep failed with exit code {output.ExitCode}: {FirstLine(output.StandardError) ?? "no message"}")));
        }

        // A file ast-grep could not read is reported on stderr while it still exits 0: that run did not check everything.
        if (ErrorLine(output.StandardError) is { } errorLine)
        {
            return Result<T>.Failure(new Error(ErrorCode.CheckEngineFailed, $"ast-grep could not check everything: {errorLine}"));
        }

        return read(output.StandardOutput);
    }

    private static string? FirstLine(string text) =>
        Lines(text).FirstOrDefault();

    private static string? ErrorLine(string text) =>
        Lines(text).FirstOrDefault(line => line.StartsWith(ErrorLinePrefix, StringComparison.Ordinal));

    private static IEnumerable<string> Lines(string text) =>
        text.Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0);
}
