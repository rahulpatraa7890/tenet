using Microsoft.Data.Sqlite;
using Tenet.Core.Config;
using Tenet.Core.Results;
using Tenet.Core.Storage;
using Tenet.Core.Text;

namespace Tenet.Cli.Init;

/// <summary>
/// How <c>tenet init</c> ends (SPEC.md §7.18 step 4; DECISIONS W4-f T3.14-1 … T3.14-6): it offers the import of this
/// repository's existing Claude Code history and, when the user config names an LLM provider other than <c>none</c>,
/// prints the <c>tenet learn</c> command for the developer to run. On a terminal it asks (default No) and imports
/// in-process on <c>y</c>; otherwise it prints the <c>tenet sync --history</c> command. The import never changes init's
/// exit code, even when it throws (T3.14-6), and Ctrl-C stops only the import; Ctrl-C at the question is No (T3.14-5).
/// Nothing here opens a network connection or calls an LLM (R-SEC-14).
/// </summary>
/// <param name="input">The developer's answer (stdin).</param>
/// <param name="output">The question, the import's messages and the notes (stdout).</param>
/// <param name="error">An import that failed (stderr, R-ERR-4).</param>
/// <param name="isTerminal">True when stdin and stdout are both terminals, so the question may be asked.</param>
/// <param name="userConfig">The user config, or null when its path cannot be found.</param>
/// <param name="import">The history import, <c>tenet sync --history</c> in-process: sync's messages, or why it failed.</param>
internal sealed class DayOneOffer(
    TextReader input,
    TextWriter output,
    TextWriter error,
    bool isTerminal,
    IUserConfig? userConfig,
    Func<CancellationToken, Task<Result<IReadOnlyList<string>>>> import)
{
    private const string Question = "Import this repository's existing Claude Code history now (no network)? [y/N] ";

    private const string SyncHistoryNote =
        "tenet init: note: To import this repository's existing Claude Code history (no network), run tenet sync --history.";

    private const string LearnNote =
        "tenet init: note: To propose rules from that history, run tenet learn; it sends redacted corrections to your LLM provider.";

    /// <summary>Makes the offer, then prints the learn command when a provider is set.</summary>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        if (!isTerminal)
        {
            await output.WriteLineAsync(SyncHistoryNote).ConfigureAwait(false);
        }
        else if (await AnsweredYesAsync(cancellationToken).ConfigureAwait(false))
        {
            await ImportAsync(cancellationToken).ConfigureAwait(false);
        }

        if (ProviderIsSet())
        {
            await output.WriteLineAsync(LearnNote).ConfigureAwait(false);
        }
    }

    // Only y (either case) is yes; anything else, an empty line, the end of input or Ctrl-C (T3.14-5) is the default, No.
    private async Task<bool> AnsweredYesAsync(CancellationToken cancellationToken)
    {
        await output.WriteAsync(Question).ConfigureAwait(false);
        await output.FlushAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var answer = await input.ReadLineAsync(cancellationToken).ConfigureAwait(false);
            return answer?.Trim() is "y" or "Y";
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return false;
        }
    }

    private async Task ImportAsync(CancellationToken cancellationToken)
    {
        Result<IReadOnlyList<string>> imported;
        try
        {
            imported = await import(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // T3.14-2: Ctrl-C stops only the import; init still ends with its own exit code.
            await FailedAsync("it was cancelled").ConfigureAwait(false);
            return;
        }
        catch (Exception exception) when (exception is SqliteException or SqliteLibraryUnavailableException or IOException)
        {
            // T3.14-6: a database or file the import cannot use (for example one that is not SQLite) is a failed import,
            // not an internal error. Only the exception's kind is shown: its text could hold paths (R-ERR-5).
            await FailedAsync(exception.GetType().Name).ConfigureAwait(false);
            return;
        }

        if (!imported.IsSuccess)
        {
            await FailedAsync(TerminalText.Escape(imported.Error.Message.ReplaceLineEndings(" "))).ConfigureAwait(false);
            return;
        }

        foreach (var message in imported.Value)
        {
            await output.WriteLineAsync(message).ConfigureAwait(false);
        }
    }

    private Task FailedAsync(string reason) =>
        error.WriteLineAsync($"tenet: history import failed: {reason}; run tenet sync --history later");

    // T3.14-3: a user config that is missing or invalid names no provider.
    private bool ProviderIsSet() =>
        userConfig?.Load() is { IsSuccess: true } loaded && loaded.Value.Llm.Provider != LlmProvider.None;
}
