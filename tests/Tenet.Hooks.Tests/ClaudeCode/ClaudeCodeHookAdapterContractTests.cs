using Tenet.Core.Hooks;
using Tenet.Hooks.ClaudeCode;

namespace Tenet.Hooks.Tests.ClaudeCode;

public sealed class ClaudeCodeHookAdapterContractTests : IHookAdapterContractTests
{
    protected override string ExpectedTool => "claude-code";

    protected override IReadOnlyDictionary<string, HookEvent> Events { get; } = new Dictionary<string, HookEvent>
    {
        ["session-start"] = HookEvent.SessionStart,
        ["model-switch"] = HookEvent.ModelSwitch,
        ["pre-tool-use"] = HookEvent.PreToolUse,
        ["post-tool-use"] = HookEvent.PostToolUse,
        ["stop"] = HookEvent.Stop,
    };

    // SPEC.md §4.2: exit 1 is Claude Code's non-blocking error; exit 2 would block the tool call or the stop.
    protected override int ExpectedFailOpenExitCode => 1;

    // SPEC.md §4.2: only PostToolUse reports violations to the model; at the other events exit 2 would block Claude Code.
    protected override IReadOnlySet<HookEvent> ReportingEvents { get; } = new HashSet<HookEvent> { HookEvent.PostToolUse };

    // SPEC.md §3.2, §7.16: only PreToolUse can deny a tool call.
    protected override IReadOnlySet<HookEvent> DenyingEvents { get; } = new HashSet<HookEvent> { HookEvent.PreToolUse };

    // SPEC.md §3.2, §4.2: exit 2 shows stderr to the model, for warn and block violations alike.
    protected override int ExpectedViolationExitCode(bool block) => 2;

    protected override string ModelChannelOf(HookOutput output) => output.StandardError;

    protected override Stream ValidPayload(string hookEvent) => ClaudeCodePayloads.Minimal();

    protected override IHookAdapter CreateAdapter() => new ClaudeCodeHookAdapter();
}
