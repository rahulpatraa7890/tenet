namespace Tenet.Core.Git;

/// <summary>The standard-output limit of each git call (R-SEC-16; SPEC.md §7.13, owner decision 2026-12-08).</summary>
internal static class GitOutputLimits
{
    /// <summary><c>config --get-regexp</c>, <c>--version</c>, <c>config --get core.hooksPath</c> and <c>rev-parse</c>: 64 KiB.</summary>
    public const int Small = 64 * 1024;

    /// <summary><c>ls-files -z --stage</c>: 1 MiB.</summary>
    public const int IndexListing = 1024 * 1024;

    /// <summary><c>log -z --name-only</c>: 16 MiB.</summary>
    public const int LogMetadata = 16 * 1024 * 1024;

    /// <summary><c>log -p</c>, the input of <c>patch-id</c>: 64 MiB.</summary>
    public const int Patches = 64 * 1024 * 1024;

    /// <summary><c>patch-id --stable</c>: 1 MiB.</summary>
    public const int PatchIds = 1024 * 1024;
}
