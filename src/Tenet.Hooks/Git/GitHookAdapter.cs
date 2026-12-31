using System.Collections.Frozen;
using Tenet.Core.Hooks;
using Tenet.Core.Results;

namespace Tenet.Hooks.Git;

/// <summary>
/// git's pre-commit and post-commit hooks (SPEC.md §3.1, §4.2; R-PAT-2). git sends these hooks no payload, so the
/// request is the event and the folder git ran the hook in. A non-zero exit stops a commit at pre-commit, so only a
/// block-mode violation exits 1; a failing Tenet exits 0.
/// </summary>
public sealed class GitHookAdapter : IHookAdapter
{
    private const int BlockCommitExitCode = 1;

    // The event words of `tenet hook git <event>` (SPEC.md §3.1).
    private static readonly FrozenDictionary<string, HookEvent> Events = new Dictionary<string, HookEvent>(StringComparer.Ordinal)
    {
        ["pre-commit"] = HookEvent.PreCommit,
        ["post-commit"] = HookEvent.PostCommit,
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <inheritdoc />
    public string Tool => HookToolName.Git;

    /// <inheritdoc />
    public Task<Result<HookRequest>> ReadRequestAsync(
        string hookEvent,
        Stream payload,
        string workingDirectory,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(hookEvent);
        ArgumentException.ThrowIfNullOrWhiteSpace(workingDirectory);

        // stdin is never read: git gives these hooks none, and run by hand it is the terminal, which would wait for input.
        var result = Events.TryGetValue(hookEvent, out var known)
            ? Result<HookRequest>.Success(new GitHookRequest(known, workingDirectory))
            : Result<HookRequest>.Failure(new Error(ErrorCode.HookEventUnknown, "git has no hook event of that name handled by Tenet."));
        return Task.FromResult(result);
    }

    /// <inheritdoc />
    public HookOutput WriteResponse(HookRequest request, HookResponse response)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(response);

        // SPEC.md §4.2: only pre-commit shows violations, then the developer's notes (notices, TENET_BYPASS lines);
        // post-commit runs after the commit, when nothing can be blocked.
        if (request.Event != HookEvent.PreCommit)
        {
            return new HookOutput(0, "", "");
        }

        var exitCode = response.ViolationMessage is not null && response.HasBlockModeViolation ? BlockCommitExitCode : 0;
        return new HookOutput(exitCode, "", (response.ViolationMessage ?? "") + (response.DeveloperNotes ?? ""));
    }

    /// <inheritdoc />
    public HookOutput FailOpen(string warning) => new(0, "", HookWarning.OneLine(warning));
}
