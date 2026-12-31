using Tenet.Checks.RulePacks;
using Tenet.Core.Checks;
using Tenet.Core.Results;
using Tenet.Core.Text;

namespace Tenet.Cli.RulePacks;

/// <summary>
/// Runs <see cref="RulePackExporter"/> for <c>tenet rule export</c> and maps the outcome to the exit codes of SPEC.md §7.20
/// (DECISIONS P3-13 (3)): 0 the pack was written; 1 nothing written (an unknown id, a rule or test file that is missing or
/// does not load, a pack over 1 MiB, a linked <c>--out</c>, a failed write); 2 a usage or config error (an id or pack name
/// that is not a slug, an invalid repo config). <c>--out</c> is resolved against the working folder. Repository text is
/// escaped (SPEC.md §7.14).
/// </summary>
internal sealed class RuleExportHandler
{
    private const string Verb = "tenet rule export";

    private readonly Func<Result<RulePackExporter>> open;
    private readonly string workingDirectory;
    private readonly TextWriter output;
    private readonly TextWriter error;

    /// <summary>A handler whose exporter <paramref name="open"/> builds, or fails with the repo config's error.</summary>
    public RuleExportHandler(Func<Result<RulePackExporter>> open, string workingDirectory, TextWriter output, TextWriter error)
    {
        ArgumentNullException.ThrowIfNull(open);
        ArgumentException.ThrowIfNullOrWhiteSpace(workingDirectory);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);
        this.open = open;
        this.workingDirectory = workingDirectory;
        this.output = output;
        this.error = error;
    }

    /// <summary>Exports <paramref name="ruleIds"/> to <paramref name="outPath"/> and returns the exit code.</summary>
    public async Task<int> RunAsync(IReadOnlyList<string> ruleIds, string outPath, CancellationToken cancellationToken)
    {
        if (ruleIds.FirstOrDefault(id => !RuleId.IsValid(id)) is { } bad)
        {
            await WriteErrorAsync(
                $"'{bad}' is not a rule id: an id is a slug of lowercase letters, digits and single dashes, at most {RuleId.MaxLength} characters.")
                .ConfigureAwait(false);
            return VerbExitCode.UsageOrConfigError;
        }

        var exporter = open();
        if (!exporter.IsSuccess)
        {
            await WriteErrorAsync(exporter.Error.Message).ConfigureAwait(false);
            return VerbExitCode.UsageOrConfigError;
        }

        var fullPath = Path.GetFullPath(outPath, workingDirectory);
        var exported = await exporter.Value.ExportAsync(ruleIds, fullPath, cancellationToken).ConfigureAwait(false);
        if (!exported.IsSuccess)
        {
            var usage = exported.Error.Code == ErrorCode.KeyFormatInvalid;
            await WriteErrorAsync(usage ? exported.Error.Message : "nothing written: " + exported.Error.Message).ConfigureAwait(false);
            return usage ? VerbExitCode.UsageOrConfigError : VerbExitCode.NotDone;
        }

        foreach (var warning in exported.Value.Warnings)
        {
            await WriteErrorAsync("warning: " + warning).ConfigureAwait(false);
        }

        await output.WriteLineAsync(Escaped(
            $"{Verb}: {exported.Value.RuleCount} rule(s) written to pack {exported.Value.Name} ({fullPath}).")).ConfigureAwait(false);
        return VerbExitCode.Success;
    }

    private Task WriteErrorAsync(string message) => error.WriteLineAsync(Escaped($"{Verb}: {message}"));

    private static string Escaped(string line) => TerminalText.Escape(line.ReplaceLineEndings(" "));
}
