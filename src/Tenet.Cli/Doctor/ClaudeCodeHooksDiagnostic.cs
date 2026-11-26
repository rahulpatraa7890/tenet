using Tenet.Cli.Init;
using Tenet.Core.Config;
using Tenet.Core.Doctor;
using Tenet.Core.Hooks;

namespace Tenet.Cli.Doctor;

/// <summary>
/// Each Claude Code hook entry <c>tenet init</c> writes is in <c>.claude/settings.json</c>, unmodified and with its
/// timeout, and no other entry runs a <c>tenet hook</c> command (SPEC.md §3.1, §7.13, §7.14). The file is read through
/// the same link-refusing reader as init, and no command from it is repeated in the result.
/// </summary>
internal sealed class ClaudeCodeHooksDiagnostic(
    string repositoryRoot, GuardedFiles files, IRepoConfig repoConfig, IReadOnlyList<ClaudeCodeHookEntry> entries) : IDiagnostic
{
    private const string Label = ClaudeCodeSettings.Label;

    /// <inheritdoc />
    public string Name => "claude-code-hooks";

    /// <inheritdoc />
    public Task<DiagnosticResult> RunAsync(CancellationToken cancellationToken) => Task.FromResult(Check());

    private DiagnosticResult Check()
    {
        var config = repoConfig.Load();
        if (!config.IsSuccess)
        {
            return DiagnosticResult.Warn("Not checked, because the repo config does not load.", "Fix the repo config first (see repo-config).");
        }

        if (!config.Value.Hooks.ClaudeCode)
        {
            return DiagnosticResult.Ok("Off in the repo config (hooks.claude_code: false).");
        }

        var read = files.ReadText(repositoryRoot, ClaudeCodeSettings.PathIn(repositoryRoot));
        if (!read.IsSuccess)
        {
            return DiagnosticResult.Fail(read.Error.Message, $"Make {Label} a regular UTF-8 file, then run `tenet init`.");
        }

        if (read.Value is not { } text)
        {
            return DiagnosticResult.Fail($"{Label} does not exist, so Claude Code runs no Tenet hook.", "Run `tenet init`.");
        }

        var settings = ClaudeCodeSettings.Parse(text);
        if (!settings.IsSuccess)
        {
            return DiagnosticResult.Fail($"{Label} cannot be checked: {settings.Error.Message}.", $"Correct {Label}, then run `tenet init`.");
        }

        var hooks = settings.Value.Hooks;
        var results = entries.Select(entry => ClaudeCodeSettings.Find(hooks, entry) switch
        {
            ClaudeCodeEntryState.Exact => DiagnosticResult.Ok($"{entry.Event} runs `{entry.Command}`."),
            ClaudeCodeEntryState.Different => DiagnosticResult.Fail(
                $"{Label}: {ClaudeCodeSettings.Differs(entry)}.", "Fix it by hand, or remove it and run `tenet init` again."),
            _ => DiagnosticResult.Fail($"{Label} has no {entry.Event} entry running `{entry.Command}`.", "Run `tenet init`."),
        }).ToList();

        var foreign = ClaudeCodeSettings.CountForeignTenetCommands(hooks, entries);
        if (foreign > 0)
        {
            results.Add(DiagnosticResult.Fail(
                $"{Label} has {foreign} hook command(s) that run `tenet hook` but are not one Tenet writes.",
                "Remove them; Tenet writes only `tenet hook <tool> <event>` entries (run `tenet init` to add any that are missing)."));
        }

        return results.All(result => result.Status == DiagnosticStatus.Ok)
            ? DiagnosticResult.Ok($"{Label} has Tenet's {entries.Count} hook entries, each with \"timeout\": {HookCommand.TimeoutSeconds}.")
            : DiagnosticResult.Combine(results);
    }
}
