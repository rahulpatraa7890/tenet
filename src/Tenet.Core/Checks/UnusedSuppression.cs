namespace Tenet.Core.Checks;

/// <summary>
/// A <c>tenet-ignore</c> comment on 1-based <paramref name="Line"/> of <paramref name="File"/> whose rule no longer matches
/// the next line (SPEC.md §7.8 step 8; DECISIONS W4-d T4.3 (4)): a warning that never changes the exit code. The file and
/// the rule id are text from the repository, so they are escaped when shown (R-SEC-9).
/// </summary>
public sealed record UnusedSuppression(string File, int Line, string RuleId);
