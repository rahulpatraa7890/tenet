using Tenet.Core.Results;

namespace Tenet.Core.Hooks;

/// <summary>
/// Turns one tool's hook payload into a <see cref="HookRequest"/>, and a <see cref="HookResponse"/> back into that tool's
/// exit code, stdout and stderr (SPEC.md §3.2, §4.2; R-PAT-2). Only the adapter knows the tool's payload and exit codes.
/// </summary>
public interface IHookAdapter
{
    /// <summary>The <c>&lt;tool&gt;</c> word of <c>tenet hook &lt;tool&gt; &lt;event&gt;</c> (<see cref="HookToolName"/>).</summary>
    string Tool { get; }

    /// <summary>
    /// Reads the call of <paramref name="hookEvent"/> (the <c>&lt;event&gt;</c> word) with its <paramref name="payload"/>
    /// (stdin) in <paramref name="workingDirectory"/>. An unknown event or an unusable payload is an expected failure.
    /// </summary>
    Task<Result<HookRequest>> ReadRequestAsync(
        string hookEvent,
        Stream payload,
        string workingDirectory,
        CancellationToken cancellationToken);

    /// <summary>
    /// The tool's output for <paramref name="response"/> to <paramref name="request"/>. Violations go to the tool's "tell the
    /// model" channel only for an event that reports them (SPEC.md §4.2); for any other event they are not shown.
    /// </summary>
    HookOutput WriteResponse(HookRequest request, HookResponse response);

    /// <summary>The tool's fail-open output (SPEC.md §4.2): never blocks the tool, and shows the one-line <paramref name="warning"/>.</summary>
    HookOutput FailOpen(string warning);
}
