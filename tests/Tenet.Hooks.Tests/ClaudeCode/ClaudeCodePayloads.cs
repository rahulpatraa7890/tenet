using System.Text;

namespace Tenet.Hooks.Tests.ClaudeCode;

/// <summary>Claude Code hook payloads for tests: the real redacted fixtures, and small hand-written ones.</summary>
internal static class ClaudeCodePayloads
{
    /// <summary>The fields every Claude Code event has (SPEC.md §3.2), with fixed values.</summary>
    public const string MinimalJson =
        """{"session_id":"s-1","transcript_path":"/work/t.jsonl","cwd":"/work/demo","hook_event_name":"Stop"}""";

    public static Stream Minimal() => FromText(MinimalJson);

    public static Stream FromText(string json) => new MemoryStream(Encoding.UTF8.GetBytes(json));

    public static Stream Fixture(string name) =>
        File.OpenRead(Path.Combine(RepositoryRoot.Find(), "tests", "fixtures", "claude-code-hooks", name));
}
