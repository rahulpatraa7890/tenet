using Tenet.Core.Logging;
using Tenet.Core.Redaction;

namespace Tenet.Core.Tests.Logging;

/// <summary>Keeps every line the logger hands to the sink, in order.</summary>
internal sealed class RecordingLogSink : ILogSink
{
    public List<string> Lines { get; } = [];

    public bool Disposed { get; private set; }

    public void Write(Redacted<string> line) => Lines.Add(line.Value);

    public void Dispose() => Disposed = true;
}
