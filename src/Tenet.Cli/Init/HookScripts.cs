using Tenet.Core.Doctor;
using Tenet.Core.Hooks;
using Tenet.Core.Init;

namespace Tenet.Cli.Init;

/// <summary>
/// Adds Tenet's line to one git hook script (SPEC.md §7.11): a new script is <c>#!/bin/sh</c> plus the line, with LF
/// line ends and executable; an existing shell script is kept and the line inserted right after its <c>#!</c> line (at
/// the top when it has none), so the script's own last command still decides its status; a script in another language
/// is left alone, because a shell line would break it. In pre-commit the line ends the hook when Tenet blocks.
/// </summary>
internal sealed class HookScripts(GuardedFiles files)
{
    private const string NewScriptHeader = "#!/bin/sh\n";

    // git stops the commit when pre-commit fails; post-commit runs after the commit, when nothing can be stopped.
    private const string StoppingHook = GitHooksStep.PreCommit;

    /// <summary>
    /// Adds the call of <paramref name="hookName"/> to the script at <paramref name="scriptPath"/>, below
    /// <paramref name="baseFolder"/>: after husky 8's loader line when <paramref name="afterHuskyLoader"/>, else after
    /// <c>#!</c>. A newly created script is reported as <paramref name="createdItem"/> for <c>.tenet/installed.yml</c>.
    /// </summary>
    public InitMessage Add(string baseFolder, string scriptPath, string displayPath, string hookName, bool afterHuskyLoader, InstalledItem? createdItem)
    {
        var command = HookCommand.For(HookToolName.Git, hookName);
        var line = HookCommand.ScriptLine(HookToolName.Git, hookName, stopsOnFailure: hookName == StoppingHook);
        var existing = files.ReadText(baseFolder, scriptPath);
        if (!existing.IsSuccess)
        {
            return new InitMessage(InitOutcome.Refused, existing.Error.Message);
        }

        if (existing.Value is { } text && MarkedLines.HasMarkedLine(text, command))
        {
            return new InitMessage(InitOutcome.Unchanged, $"{displayPath} already runs `{command}`.");
        }

        if (existing.Value is { } script && !MarkedLines.IsShellScript(script))
        {
            return new InitMessage(
                InitOutcome.Refused,
                $"{displayPath} is not a shell script, so Tenet did not change it. Make it run `{command}` yourself.");
        }

        var updated = existing.Value switch
        {
            null => NewScriptHeader + line + "\n",
            var kept when afterHuskyLoader => MarkedLines.InsertAfterHuskyLoaderLine(kept, line),
            var kept => MarkedLines.InsertAfterInterpreterLine(kept, line),
        };
        var written = files.WriteText(baseFolder, scriptPath, updated, executable: true);
        if (!written.IsSuccess)
        {
            return new InitMessage(InitOutcome.Refused, written.Error.Message);
        }

        return existing.Value is null
            ? new InitMessage(InitOutcome.Changed, $"Created {displayPath}, which runs `{command}`.")
            {
                Created = createdItem is { } item ? [item] : [],
            }
            : new InitMessage(InitOutcome.Changed, $"Added `{command}` to {displayPath}, before the script's own commands.");
    }

    /// <summary>
    /// Checks, reading only, that the script at <paramref name="scriptPath"/> has exactly the line <see cref="Add"/> writes
    /// for <paramref name="hookName"/>, once and where <see cref="Add"/> puts it (after husky 8's loader when
    /// <paramref name="afterHuskyLoader"/>), and no other line carrying Tenet's marker (SPEC.md §7.13, §7.14). No line of the
    /// script is repeated in the result: it comes from the repository.
    /// </summary>
    public DiagnosticResult Inspect(string baseFolder, string scriptPath, string displayPath, string hookName, bool afterHuskyLoader)
    {
        var command = HookCommand.For(HookToolName.Git, hookName);
        var line = HookCommand.ScriptLine(HookToolName.Git, hookName, stopsOnFailure: hookName == StoppingHook);
        var existing = files.ReadText(baseFolder, scriptPath);
        if (!existing.IsSuccess)
        {
            return DiagnosticResult.Fail(existing.Error.Message, $"Make {displayPath} a regular UTF-8 file, then run `tenet init`.");
        }

        if (existing.Value is not { } text)
        {
            return DiagnosticResult.Fail($"{displayPath} does not exist, so git does not run `{command}`.", "Run `tenet init`.");
        }

        var marked = MarkedLines.MarkedLinesOf(text);
        if (marked.Any(found => found != line))
        {
            return DiagnosticResult.Fail(
                $"{displayPath} has a line marked `{HookCommand.Marker}` that is not exactly what Tenet writes (`{line}`).",
                $"Change it back to `{line}`, or remove it and run `tenet init`.");
        }

        if (marked.Count == 0)
        {
            return DiagnosticResult.Fail($"{displayPath} does not run `{command}`.", "Run `tenet init`.");
        }

        // Where init puts the line: the script without it, given to init's own insertion, must give the script back.
        // Anywhere later, an earlier `exit` or `exec` (or a failing command under `set -e`) would skip Tenet.
        var withoutTenet = MarkedLines.RemoveLines(text, line);
        var placed = afterHuskyLoader
            ? MarkedLines.InsertAfterHuskyLoaderLine(withoutTenet, line)
            : MarkedLines.InsertAfterInterpreterLine(withoutTenet, line);
        var after = afterHuskyLoader ? "the #! line (or husky's loader line)" : "the #! line (or at the top when there is none)";
        return placed == text
            ? DiagnosticResult.Ok($"{displayPath} runs `{command}`.")
            : DiagnosticResult.Fail(
                $"{displayPath} runs `{command}`, but not once and right after {after}, so commands before it can skip Tenet.",
                $"Move `{line}` to right after {after}, or remove it and run `tenet init`.");
    }
}
