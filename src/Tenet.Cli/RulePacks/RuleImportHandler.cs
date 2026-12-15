using System.Globalization;
using Tenet.Agent.RulePacks;
using Tenet.Core.Repository;
using Tenet.Core.Results;
using Tenet.Core.Text;

namespace Tenet.Cli.RulePacks;

/// <summary>
/// Runs <see cref="RulePackImportService"/> for <c>tenet rule import</c> on the repository of the working folder and maps
/// the outcome to the exit codes of SPEC.md §7.20 (DECISIONS P3-13 (10)): 0 at least one candidate stored; 1 none; 2 no
/// Tenet repository here, an invalid repo config, a database that is refused or newer than Tenet, a pack that cannot be
/// read, or a rules folder that cannot be read; 3 a check engine, git, backtest or database failure, which stops the run
/// (candidates already stored stay). One line per rule on stdout, then a summary; pack text is escaped (SPEC.md §7.14).
/// </summary>
internal sealed class RuleImportHandler
{
    private const string Verb = "tenet rule import";

    private static readonly HashSet<ErrorCode> SetupErrors =
        [ErrorCode.ConfigInvalid, ErrorCode.FileNotFound, ErrorCode.PathIsLink, ErrorCode.DatabaseNewerThanTenet, ErrorCode.KeyFormatInvalid];

    private readonly TextWriter output;
    private readonly TextWriter error;
    private readonly Func<string> workingDirectory;
    private readonly Func<string, CancellationToken, Task<Result<RuleImportGraph>>> open;

    /// <summary>
    /// A handler for the working folder <paramref name="workingDirectory"/>; <paramref name="open"/> builds the import's
    /// objects for a repository root, or fails with its config or database error.
    /// </summary>
    public RuleImportHandler(
        TextWriter output, TextWriter error, Func<string> workingDirectory, Func<string, CancellationToken, Task<Result<RuleImportGraph>>> open)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);
        ArgumentNullException.ThrowIfNull(workingDirectory);
        ArgumentNullException.ThrowIfNull(open);
        this.output = output;
        this.error = error;
        this.workingDirectory = workingDirectory;
        this.open = open;
    }

    /// <summary>Imports the pack at <paramref name="path"/> and returns the exit code.</summary>
    public async Task<int> RunAsync(string path, CancellationToken cancellationToken)
    {
        var folder = workingDirectory();
        if (TenetFolder.FindRepositoryRoot(folder) is not { } repoRoot)
        {
            await error.WriteLineAsync(
                "tenet: no Tenet repository here: run tenet rule import inside a git repository that has a .tenet folder (tenet init).")
                .ConfigureAwait(false);
            return VerbExitCode.UsageOrConfigError;
        }

        var graph = await open(repoRoot, cancellationToken).ConfigureAwait(false);
        if (!graph.IsSuccess)
        {
            await WriteErrorAsync(graph.Error.Message).ConfigureAwait(false);
            return SetupErrors.Contains(graph.Error.Code) ? VerbExitCode.UsageOrConfigError : VerbExitCode.InternalFailure;
        }

        using var opened = graph.Value;
        var imported = await opened.Service.ImportAsync(Path.GetFullPath(path, folder), cancellationToken).ConfigureAwait(false);
        if (!imported.IsSuccess)
        {
            var unreadable = imported.Error.Code is ErrorCode.ConfigInvalid or ErrorCode.FileNotFound or ErrorCode.PathIsLink;
            await WriteErrorAsync(unreadable && imported.Error.Message.StartsWith("the pack", StringComparison.Ordinal)
                ? "the pack cannot be read: " + imported.Error.Message
                : imported.Error.Message).ConfigureAwait(false);
            return SetupErrors.Contains(imported.Error.Code) ? VerbExitCode.UsageOrConfigError : VerbExitCode.InternalFailure;
        }

        return await ReportAsync(imported.Value).ConfigureAwait(false);
    }

    private async Task<int> ReportAsync(RulePackImport import)
    {
        foreach (var item in import.Items)
        {
            var rule = item.SourceRuleId is { } id ? $"rule {item.Position} ({id})" : $"rule {item.Position}";
            if (item.CandidateId is { } candidateId)
            {
                await WriteAsync($"{rule}: stored as candidate {candidateId} ({item.RuleId}).").ConfigureAwait(false);
                if (item.FixDropped is { } reason)
                {
                    await WriteAsync($"{rule}: its fix was dropped: {reason}").ConfigureAwait(false);
                }
            }
            else
            {
                await WriteAsync($"{rule}: refused: {item.Refusal}").ConfigureAwait(false);
            }
        }

        var stored = import.Items.Count(item => item.CandidateId is not null);
        await WriteAsync(string.Create(
            CultureInfo.InvariantCulture,
            $"{stored} candidate(s) stored from pack {import.PackName}, {import.Items.Count - stored} rule(s) refused.")).ConfigureAwait(false);
        if (import.Failure is { } failure)
        {
            await WriteErrorAsync("stopped: " + failure.Message).ConfigureAwait(false);
            return VerbExitCode.InternalFailure;
        }

        return stored > 0 ? VerbExitCode.Success : VerbExitCode.NotDone;
    }

    private Task WriteAsync(string message) => output.WriteLineAsync(Escaped($"{Verb}: {message}"));

    private Task WriteErrorAsync(string message) => error.WriteLineAsync(Escaped($"{Verb}: {message}"));

    private static string Escaped(string line) => TerminalText.Escape(line.ReplaceLineEndings(" "));
}

/// <summary>The import service and the log it writes to; disposing it closes the log.</summary>
internal sealed class RuleImportGraph(RulePackImportService service, IDisposable log) : IDisposable
{
    public RulePackImportService Service { get; } = service;

    public void Dispose() => log.Dispose();
}
