using Tenet.Core.Hooks;
using Tenet.Hooks.Git;

namespace Tenet.Hooks.Tests.Git;

public sealed class GitHookAdapterContractTests : IHookAdapterContractTests
{
    protected override string ExpectedTool => "git";

    protected override IReadOnlyDictionary<string, HookEvent> Events { get; } = new Dictionary<string, HookEvent>
    {
        ["pre-commit"] = HookEvent.PreCommit,
        ["post-commit"] = HookEvent.PostCommit,
    };

    // SPEC.md §4.2: a failing Tenet never stops a commit.
    protected override int ExpectedFailOpenExitCode => 0;

    // SPEC.md §4.2: pre-commit reports violations; post-commit runs after the commit and reports nothing.
    protected override IReadOnlySet<HookEvent> ReportingEvents { get; } = new HashSet<HookEvent> { HookEvent.PreCommit };

    // git hooks deny no tool call; a pre-commit block is a violation exit, not a denial (SPEC.md §4.2).
    protected override IReadOnlySet<HookEvent> DenyingEvents { get; } = new HashSet<HookEvent>();

    // SPEC.md §4.2: the message is always shown; only a block-mode violation stops the commit.
    protected override int ExpectedViolationExitCode(bool block) => block ? 1 : 0;

    protected override string ModelChannelOf(HookOutput output) => output.StandardError;

    // git sends no payload; the hook's stdin is empty.
    protected override Stream ValidPayload(string hookEvent) => new MemoryStream();

    protected override IHookAdapter CreateAdapter() => new GitHookAdapter();
}
