namespace Tenet.Core.Git;

/// <summary>The tracked files listed by <see cref="TrackedFileListing"/>, and whether that is every one of them.</summary>
public sealed record TrackedFiles(IReadOnlyList<GitIndexEntry> Entries, bool Complete);
