namespace Tenet.Core.Domain;

/// <summary>
/// How many live AI edits one model made to one file on one UTC day (SPEC.md §7.21; FR-26). <c>Model</c> is the stored
/// name, never <c>unknown</c>; <c>File</c> is repo-relative.
/// </summary>
public sealed record ModelEditCount(string Model, string File, DateOnly Day, int Edits);
