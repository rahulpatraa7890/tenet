namespace Tenet.Core.Git;

/// <summary>Where git runs a repository's hooks (SPEC.md §7.11).</summary>
/// <param name="ConfiguredPath">The value of <c>core.hooksPath</c> as git reads it, or null when it is not set.</param>
/// <param name="Directory">The full path of the folder git runs hooks from: <c>core.hooksPath</c>, else <c>.git/hooks</c>.</param>
public sealed record GitHooksLocation(string? ConfiguredPath, string Directory);
