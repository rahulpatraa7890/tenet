using Tenet.Core.Redaction;

namespace Tenet.Core.Logging;

/// <summary>Where finished log lines go (SPEC.md §5.9). It accepts only redacted text, so an unredacted line does not compile (R-SEC-1).</summary>
public interface ILogSink : IDisposable
{
    /// <summary>Appends one finished, redacted line; a failure to write is swallowed, never thrown to the caller.</summary>
    void Write(Redacted<string> line);
}
