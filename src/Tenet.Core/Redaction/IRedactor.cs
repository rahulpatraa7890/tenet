namespace Tenet.Core.Redaction;

/// <summary>Removes secrets from text before it is stored, logged, written to a file or sent to an LLM (R-SEC-1).</summary>
public interface IRedactor
{
    /// <summary>Replaces every secret in <paramref name="text"/> with <c>[REDACTED:&lt;kind&gt;]</c> (SPEC.md §8).</summary>
    Redacted<string> Redact(string text);
}
