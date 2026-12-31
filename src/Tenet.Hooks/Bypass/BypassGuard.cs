using Tenet.Core.Hooks;
using Tenet.Core.Results;

namespace Tenet.Hooks.Bypass;

/// <summary>
/// The bypass guard of the <c>pre-tool-use</c> hook (SPEC.md §7.16, FR-21): when <c>hooks.bypass_guard</c> is on, a shell
/// command that skips git's hooks (<c>git commit</c>, <c>push</c>, <c>merge</c>, <c>rebase</c> or <c>am</c> with
/// <c>--no-verify</c>, <c>core.hooksPath</c> changed through <c>git -c</c>, <c>git config</c> or <c>GIT_CONFIG_*</c>, the
/// switches of husky and lefthook, also inside a shell wrapper; DECISIONS T4.7-1, T4.7-5, T4.7-7), that mentions
/// <c>TENET_BYPASS</c> (the developer's escape hatch, never the model's; DECISIONS W4-d), or that runs a developer-only
/// <c>tenet</c> verb (DECISIONS W4-f T4.6-1; its own message, T4.7-6) is denied with a fixed message. It only reads the
/// command: it runs nothing, writes nothing and never answers "allow", so Claude Code's own permission handling still
/// decides every other call.
/// </summary>
public sealed class BypassGuard
{
    /// <summary>The denial of a command that skips hooks, shown to the model (SPEC.md §7.16).</summary>
    public const string Message = "tenet: do not skip hooks. Fix the reported violations, or ask the developer.";

    /// <summary>The denial of a developer-only <c>tenet</c> verb (SPEC.md §7.16, DECISIONS T4.7-6).</summary>
    public const string DeveloperOnlyMessage = "tenet: only the developer runs this command. Ask them.";

    private readonly bool enabled;

    /// <summary>Creates the guard; <paramref name="enabled"/> is the repository's <c>hooks.bypass_guard</c>.</summary>
    public BypassGuard(bool enabled) => this.enabled = enabled;

    /// <summary>The <see cref="HookWork"/> of <c>pre-tool-use</c>: a denial, or <see cref="HookResponse.Nothing"/>.</summary>
    public Task<Result<HookResponse>> RunAsync(HookRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var reason = enabled && request is AgentHookRequest { ShellCommand: { } command } agentRequest
            ? DenyReason(command, agentRequest.ShellSyntax, cancellationToken)
            : null;
        return Task.FromResult(Result<HookResponse>.Success(reason is null ? HookResponse.Nothing : HookResponse.Deny(reason)));
    }

    private static string? DenyReason(string command, ShellSyntax syntax, CancellationToken cancellationToken)
    {
        if (HookSkippingCommand.IsIn(command, syntax, cancellationToken)
            || HookSkippingVariable.IsIn(command)
            || BypassVariableMention.IsIn(command))
        {
            return Message;
        }

        return DeveloperOnlyCommand.IsIn(command) ? DeveloperOnlyMessage : null;
    }
}
