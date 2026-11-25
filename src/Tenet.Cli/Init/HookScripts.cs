using Tenet.Core.Hooks;
using Tenet.Core.Init;

namespace Tenet.Cli.Init;

/// <summary>
/// Adds Tenet's line to one git hook script (SPEC.md §7.11): a new script is <c>#!/bin/sh</c> plus the line, with LF
/// line ends and executable; an existing shell script is kept and the line appended; a script in another language is
/// left alone, because a shell line would break it.
/// </summary>
internal sealed class HookScripts(GuardedFiles files)
{
    private const string NewScriptHeader = "#!/bin/sh\n";

    /// <summary>Adds the call of <paramref name="hookName"/> to the script at <paramref name="scriptPath"/>, below <paramref name="baseFolder"/>.</summary>
    public InitMessage Add(string baseFolder, string scriptPath, string displayPath, string hookName)
    {
        var command = HookCommand.For(HookToolName.Git, hookName);
        var line = HookCommand.MarkedLine(HookToolName.Git, hookName);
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

        var written = files.WriteText(
            baseFolder, scriptPath, existing.Value is { } kept ? MarkedLines.Append(kept, [line]) : NewScriptHeader + line + "\n", executable: true);
        return !written.IsSuccess
            ? new InitMessage(InitOutcome.Refused, written.Error.Message)
            : new InitMessage(
                InitOutcome.Changed,
                existing.Value is null ? $"Created {displayPath}, which runs `{command}`." : $"Added `{command}` to the end of {displayPath}.");
    }
}
