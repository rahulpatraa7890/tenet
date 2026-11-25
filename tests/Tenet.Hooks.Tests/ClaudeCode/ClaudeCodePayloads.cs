using System.Text;

namespace Tenet.Hooks.Tests.ClaudeCode;

/// <summary>Claude Code hook payloads for tests: the real redacted fixtures, and small hand-written ones.</summary>
internal static class ClaudeCodePayloads
{
    /// <summary>Where the hand-written payloads put <c>{cwd}</c>: a fully qualified path on this system.</summary>
    public const string CwdPlaceholder = "{cwd}";

    /// <summary>The fields every Claude Code event has (SPEC.md §3.2), with fixed values.</summary>
    public const string MinimalTemplate =
        """{"session_id":"s-1","transcript_path":"/work/t.jsonl","cwd":{cwd},"hook_event_name":"Stop"}""";

    /// <summary>The <c>cwd</c> of the hand-written payloads.</summary>
    public static string Cwd => OperatingSystem.IsWindows() ? @"C:\work\demo" : "/work/demo";

    public static string MinimalJson => WithCwd(MinimalTemplate);

    /// <summary><paramref name="template"/> with <see cref="CwdPlaceholder"/> replaced by <see cref="Cwd"/> as a JSON string.</summary>
    public static string WithCwd(string template) =>
        template.Replace(CwdPlaceholder, ClaudeCodeHookFixtures.JsonString(Cwd), StringComparison.Ordinal);

    public static Stream Minimal() => FromText(MinimalJson);

    public static Stream FromText(string json) => new MemoryStream(Encoding.UTF8.GetBytes(json));

    public static Stream Fixture(string name) => new MemoryStream(ClaudeCodeHookFixtures.Read(name));
}
