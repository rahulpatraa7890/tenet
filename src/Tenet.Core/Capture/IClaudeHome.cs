namespace Tenet.Core.Capture;

/// <summary>
/// The Claude Code data folder (SPEC.md §6): <c>CLAUDE_CONFIG_DIR</c>, else <c>~/.claude</c>. Injected, so tests use a
/// fixture folder and never the real home folder (R-TEST-4).
/// </summary>
public interface IClaudeHome
{
    /// <summary>The folder as a fully qualified path, or null when it is not known.</summary>
    string? Folder { get; }
}
