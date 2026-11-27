using Tenet.Capture.Commits;
using Tenet.Core.Hooks;
using Tenet.Core.Results;

namespace Tenet.Hooks.Capture;

/// <summary>The git post-commit hook (SPEC.md §3.1): records the commit just made (§7.1 commits).</summary>
public sealed class PostCommitCapture
{
    private readonly CommitRecorder commits;

    /// <summary>Creates the post-commit work that records HEAD with <paramref name="commits"/>.</summary>
    public PostCommitCapture(CommitRecorder commits)
    {
        ArgumentNullException.ThrowIfNull(commits);
        this.commits = commits;
    }

    /// <summary>The <see cref="HookWork"/> of post-commit.</summary>
    public async Task<Result<HookResponse>> RunAsync(HookRequest request, CancellationToken cancellationToken)
    {
        var recorded = await commits.RecordHeadAsync(cancellationToken).ConfigureAwait(false);
        return recorded.IsSuccess
            ? Result<HookResponse>.Success(HookResponse.Nothing)
            : Result<HookResponse>.Failure(recorded.Error);
    }
}
