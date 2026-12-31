namespace Tenet.Checks.Fixes;

/// <summary>A file <c>tenet fix</c> could not fix, and why (SPEC.md §7.19 step 5); nothing was written to it.</summary>
public sealed record FixFailure(string File, string Reason);
