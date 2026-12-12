namespace Tenet.Core.Checks;

/// <summary>
/// A notice from a hit filter (SPEC.md §7.8 step 3) about <paramref name="File"/>, at 1-based <paramref name="Line"/>, or 0
/// for the whole file. <paramref name="File"/> and <paramref name="Message"/> hold a path from the repository, so they are
/// escaped for the terminal when shown (R-SEC-9).
/// </summary>
public sealed record HitFilterNotice(string File, int Line, string Message);
