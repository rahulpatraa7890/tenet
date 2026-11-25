namespace Tenet.Core.Domain;

/// <summary>One place where a rule matches code. <c>Line</c> is 1-based; <c>File</c> is repo-relative with forward slashes.</summary>
public sealed record Hit(string RuleId, string File, int Line);
