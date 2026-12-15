namespace Tenet.Core.Git;

/// <summary>The standard-output limit of each git call (R-SEC-16; SPEC.md §7.13, owner decision 2026-12-08).</summary>
internal static class GitOutputLimits
{
    /// <summary><c>--version</c>, <c>config --get core.hooksPath</c> and <c>rev-parse</c>: 64 KiB.</summary>
    public const int Small = 64 * 1024;

    /// <summary>
    /// <c>config -z --list</c>, the whole config read for the filter drivers: 1 MiB (a large <c>.git/config</c> can pass
    /// 64 KiB). Over it the call fails; a cut-off listing is never read (DECISIONS CI-a).
    /// </summary>
    public const int ConfigListing = 1024 * 1024;

    /// <summary><c>ls-files -z --stage</c>: 1 MiB.</summary>
    public const int IndexListing = 1024 * 1024;

    /// <summary><c>log -z --name-only</c>: 16 MiB.</summary>
    public const int LogMetadata = 16 * 1024 * 1024;

    /// <summary><c>log -p</c>, the input of <c>patch-id</c>: 64 MiB.</summary>
    public const int Patches = 64 * 1024 * 1024;

    /// <summary><c>patch-id --stable</c>: 1 MiB.</summary>
    public const int PatchIds = 1024 * 1024;

    /// <summary>
    /// The diffs of <c>tenet check</c> and the hooks that check (<c>diff HEAD</c>, <c>diff --cached</c>, the unstaged diff
    /// and a commit's diff): 16 MiB (DECISIONS W4-d T4.3 (5), T4.3-10).
    /// </summary>
    public const int Diff = 16 * 1024 * 1024;

    /// <summary>
    /// <c>show :0:&lt;path&gt;</c> of a partly staged file of <c>--staged</c>: 1 MiB, the snippet limit it is checked with
    /// (SPEC.md §7.13; DECISIONS T4.5-a9).
    /// </summary>
    public const int StagedFile = 1024 * 1024;
}
