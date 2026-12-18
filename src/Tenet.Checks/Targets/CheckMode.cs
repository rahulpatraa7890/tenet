namespace Tenet.Checks.Targets;

/// <summary>Which files and lines <c>tenet check</c> looks at (SPEC.md §2; DECISIONS W4-d T4.5 (1), (3), (8)).</summary>
public enum CheckMode
{
    /// <summary>The working tree against <c>HEAD</c> plus untracked files; under <c>--ci</c>, <c>HEAD^1..HEAD</c>.</summary>
    Changed,

    /// <summary>What the next commit would contain: the index against <c>HEAD</c>.</summary>
    Staged,

    /// <summary>Every tracked and untracked file, every line; unused suppressions are reported too.</summary>
    All,
}
