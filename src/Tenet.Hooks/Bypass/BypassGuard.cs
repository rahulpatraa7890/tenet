using Tenet.Core.Hooks;
using Tenet.Core.Results;

namespace Tenet.Hooks.Bypass;

/// <summary>
/// The bypass guard of the <c>pre-tool-use</c> hook (SPEC.md §7.16, FR-21): when <c>hooks.bypass_guard</c> is on, a shell
/// command that runs a <c>git commit</c> or <c>git push</c> skipping git's hooks, or that mentions <c>TENET_BYPASS</c>
/// (the developer's escape hatch, never the model's; DECISIONS W4-d), is denied with the fixed message. It only
/// reads the command: it runs nothing, writes nothing and never answers "allow", so Claude Code's own permission handling
/// still decides every other call.
/// </summary>
public sealed class BypassGuard
{
    /// <summary>The denial shown to the model (SPEC.md §7.16).</summary>
    public const string Message = "tenet: do not skip hooks. Fix the reported violations, or ask the developer.";

    private readonly bool enabled;

    /// <summary>Creates the guard; <paramref name="enabled"/> is the repository's <c>hooks.bypass_guard</c>.</summary>
    public BypassGuard(bool enabled) => this.enabled = enabled;

    /// <summary>The <see cref="HookWork"/> of <c>pre-tool-use</c>: a denial, or <see cref="HookResponse.Nothing"/>.</summary>
    public Task<Result<HookResponse>> RunAsync(HookRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var deny = enabled
            && request is AgentHookRequest { ShellCommand: { } command }
            && (HookSkippingCommand.IsIn(command, cancellationToken) || BypassVariableMention.IsIn(command));
        return Task.FromResult(Result<HookResponse>.Success(deny ? HookResponse.Deny(Message) : HookResponse.Nothing));
    }
}
