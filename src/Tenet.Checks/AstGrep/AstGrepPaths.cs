namespace Tenet.Checks.AstGrep;

/// <summary>
/// Where Tenet's own ast-grep files are: the pinned binary and the fixed config beside it (SPEC.md §7.13; DECISIONS
/// P3-2). Both come from Tenet's install, never from a repository.
/// </summary>
public sealed record AstGrepPaths(string Binary, string Config);
