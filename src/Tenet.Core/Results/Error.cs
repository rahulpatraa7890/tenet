namespace Tenet.Core.Results;

/// <summary>An expected failure: what went wrong, by code, and a message safe to show (never a secret, R-ERR-5).</summary>
public sealed record Error(ErrorCode Code, string Message);
