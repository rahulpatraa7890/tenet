namespace Tenet.Core.Storage;

/// <summary>
/// A file of a session's AI edits (SPEC.md §7.10 half-done files): the time of its newest AI edit, and the committer
/// date of the newest recorded commit whose files list it (an exact, ordinal match), or null when no commit lists it.
/// </summary>
public sealed record EditedFile(string File, DateTimeOffset LastEditedAt, DateTimeOffset? LastCommittedAt);
