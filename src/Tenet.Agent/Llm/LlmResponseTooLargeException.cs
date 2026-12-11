namespace Tenet.Agent.Llm;

/// <summary>
/// An LLM response body passed its size limit while it was read (R-SEC-16, SPEC.md §7.13). Thrown inside the
/// <c>IChatClient</c> pipeline, which has no other channel; <see cref="LlmCallRunner"/> turns it into an invalid output.
/// </summary>
public sealed class LlmResponseTooLargeException : Exception
{
    /// <summary>Creates the exception; its message is fixed text, safe to show (R-ERR-5).</summary>
    public LlmResponseTooLargeException()
        : base(FormattableString.Invariant($"The LLM response body is larger than {LlmLimits.MaxResponseBytes} bytes; it was not read further."))
    {
    }
}
