namespace Tenet.Core.Git;

/// <summary>Where git runs a repository's hooks (SPEC.md §7.11).</summary>
/// <param name="ConfiguredPath">The value of <c>core.hooksPath</c> as git reads it, or null when it is not set.</param>
/// <param name="Directory">The full path of the folder git runs hooks from: <c>core.hooksPath</c>, else <c>.git/hooks</c>.</param>
/// <param name="GitDirectoryHooks">
/// The full path of the hooks folder of the git directory (<c>.git/hooks</c>; for a linked worktree, the main repository's),
/// whatever <c>core.hooksPath</c> says: the one fixed folder of the <c>git_pre_commit</c> and <c>git_post_commit</c> flags (§7.15).
/// </param>
public sealed record GitHooksLocation(string? ConfiguredPath, string Directory, string GitDirectoryHooks);
