namespace Tenet.Core.Processes;

/// <summary>
/// An executable and its arguments, each passed to the process as-is, never joined into one shell string (R-AOT-5).
/// <paramref name="StandardInput"/> is written to the child byte for byte and then closed (git patch-id reads git's
/// raw patch there); when it is null the child's stdin is closed at once.
/// </summary>
public sealed record ProcessRequest(string FileName, IReadOnlyList<string> Arguments, byte[]? StandardInput = null);
