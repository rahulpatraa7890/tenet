namespace Tenet.Core.Repository;

/// <summary>
/// A file Tenet asked about that git tracks: <paramref name="File"/> as Tenet named it (repository-relative, forward
/// slashes) and <paramref name="IndexPath"/>, the path git's index has for it, which can differ in upper and lower case or
/// be an 8.3 short-name spelling (SPEC.md §5.7). <c>git rm --cached</c> needs the index path.
/// </summary>
public sealed record TrackedFile(string File, string IndexPath);
