namespace Tenet.Core.Processes;

/// <summary>An executable and its arguments, each passed to the process as-is, never joined into one shell string (R-AOT-5).</summary>
public sealed record ProcessRequest(string FileName, IReadOnlyList<string> Arguments);
