namespace Tenet.Core.Processes;

/// <summary>
/// An executable and its arguments, each passed to the process as-is, never joined into one shell string (R-AOT-5).
/// <paramref name="MaxOutputBytes"/> is the most stdout may hold (R-SEC-16, SPEC.md §6, §7.13): one byte more and the
/// process is stopped and the run fails with <see cref="Results.ErrorCode.ProcessOutputTooLarge"/>.
/// <paramref name="StandardInput"/> is written to the child byte for byte and then closed (git patch-id reads git's
/// raw patch there); when it is null the child's stdin is closed at once.
/// <paramref name="WorkingDirectory"/>, when set, is where the child runs (ast-grep matches rule globs relative to it);
/// when null it runs where Tenet runs. git calls leave it null and name the repository with <c>-C</c> (DECISIONS P3-2).
/// </summary>
public sealed record ProcessRequest(
    string FileName,
    IReadOnlyList<string> Arguments,
    int MaxOutputBytes,
    byte[]? StandardInput = null,
    string? WorkingDirectory = null);
