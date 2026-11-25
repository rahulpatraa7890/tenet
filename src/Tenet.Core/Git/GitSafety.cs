namespace Tenet.Core.Git;

/// <summary>
/// What GitCommandLine needs to make one git call safe in one repository: the repository root, Tenet's own empty
/// attributes file, the filter drivers named in the repository's config (each is blanked) and the empty tree of the
/// repository's object format (for <c>--attr-source</c>).
/// </summary>
internal sealed record GitSafety(
    string RepositoryRoot,
    string EmptyAttributesFile,
    IReadOnlyList<string> FilterDrivers,
    string EmptyTree);
