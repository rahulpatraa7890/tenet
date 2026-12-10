namespace Tenet.Capture.History;

/// <summary>Where and when a transcript was recorded: its cwd, and its first timestamp when one was found (P2-12b).</summary>
internal sealed record TranscriptStart(string Cwd, DateTimeOffset? FirstTimestamp);
