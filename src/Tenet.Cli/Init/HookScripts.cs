using Tenet.Core.Hooks;
using Tenet.Core.Init;

namespace Tenet.Cli.Init;

/// <summary>
/// Adds Tenet's line to one git hook script (SPEC.md §7.11): a new script is <c>#!/bin/sh</c> plus the line, with LF
/// line ends and executable; an existing shell script is kept and the line inserted right after its <c>#!</c> line (at
/// the top when it has none), so the script's own last command still decides its status; a script in another language
/// is left alone, because a shell line would break it. In pre-commit the line ends the hook when Tenet blocks.
/// </summary>
internal sealed class HookScripts(GuardedFiles files, GuardedDeletions deletions)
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
    /// Removes the line <see cref="Add"/> writes for <paramref name="hookName"/> from the script at
    /// <paramref name="scriptPath"/> (SPEC.md §7.15), giving back the script as it was before init. Another line that
    /// carries Tenet's marker differs from what Tenet writes, so it is reported and kept. The script is deleted only when
    /// <paramref name="installed"/> lists it as <paramref name="createdItem"/> and nothing but <c>#!/bin/sh</c> is left; a
    /// listed script that is already gone is reported as removed, so its flag is cleared.
    /// </summary>
    public IReadOnlyList<InitMessage> Remove(
        string baseFolder, string scriptPath, string displayPath, string hookName, InstalledItem? createdItem, IReadOnlySet<InstalledItem> installed)
    {
        var command = HookCommand.For(HookToolName.Git, hookName);
        var read = files.ReadText(baseFolder, scriptPath);
        if (!read.IsSuccess)
        {
            return [new InitMessage(InitOutcome.Refused, read.Error.Message)];
        }

        // A recorded script that is already gone has its flag cleared too (owner decision 2026-11-26); a link was refused above.
        if (read.Value is not { } script)
        {
            return createdItem is { } gone && installed.Contains(gone)
                ? [new InitMessage(InitOutcome.Note, $"{displayPath}, which tenet init created, is already gone.") { Removed = [gone] }]
                : [];
        }

        var kept = MarkedLines.RemoveLine(script, HookCommand.ScriptLine(HookToolName.Git, hookName, stopsOnFailure: hookName == StoppingHook));
        var messages = MarkedLines.MarkedLinesOf(kept)
            .Select(line => new InitMessage(
                InitOutcome.Refused,
                $"{displayPath}: the line `{line.Trim()}` carries Tenet's marker but is not what Tenet writes, so Tenet kept it. Remove it yourself if you do not need it."))
            .ToList();
        var created = createdItem is { } item && installed.Contains(item);
        if (created && kept == NewScriptHeader)
        {
            var deleted = deletions.DeleteFile(baseFolder, scriptPath);
            messages.Add(deleted.IsSuccess
                ? new InitMessage(InitOutcome.Changed, $"Deleted {displayPath}, which tenet init created.") { Removed = [createdItem!.Value] }
                : new InitMessage(InitOutcome.Refused, deleted.Error.Message));
            return messages;
        }

        if (kept != script)
        {
            var written = files.WriteText(baseFolder, scriptPath, kept, executable: true);
            messages.Add(written.IsSuccess
                ? new InitMessage(InitOutcome.Changed, $"Removed `{command}` from {displayPath}.")
                : new InitMessage(InitOutcome.Refused, written.Error.Message));
        }
        else if (messages.Count == 0)
        {
            messages.Add(new InitMessage(InitOutcome.Unchanged, $"{displayPath} does not run Tenet."));
        }

        if (created)
        {
            messages.Add(new InitMessage(InitOutcome.Note, $"Kept {displayPath}: tenet init created it, but it has other content now."));
        }

        return messages;
    }
}
