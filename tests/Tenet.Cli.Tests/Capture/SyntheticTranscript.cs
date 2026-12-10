using System.Text.Encodings.Web;
using System.Text.Json;

namespace Tenet.Cli.Tests.Capture;

/// <summary>
/// Synthetic Claude Code transcript lines in the shapes of tests/fixtures/claude-code, each ending in <c>\n</c>. File paths
/// are built by the caller with <see cref="Path.Combine(string, string)"/>, so the lines hold on every system.
/// </summary>
internal static class SyntheticTranscript
{
    public const string Model = "claude-haiku-5-5";

    public static string User(string text, int second = 0) =>
        $$"""{"type":"user","message":{"role":"user","content":{{Json(text)}}},"timestamp":"{{Time(second)}}"}""" + "\n";

    public static string Write(string file, string content, int second = 0) =>
        Assistant(ToolUse("Write", $$"""{"file_path":{{Json(file)}},"content":{{Json(content)}}}"""), second);

    public static string Edit(string file, string oldText, string newText, int second = 0) =>
        Assistant(ToolUse("Edit", $$"""{"file_path":{{Json(file)}},"old_string":{{Json(oldText)}},"new_string":{{Json(newText)}}}"""), second);

    public static string Bash(string command, int second = 0) =>
        Assistant(ToolUse("Bash", $$"""{"command":{{Json(command)}}}"""), second);

    /// <summary>One assistant line with a text reply only.</summary>
    public static string Reply(string text, int second = 0) =>
        Assistant($$"""{"type":"text","text":{{Json(text)}}}""", second);

    public static string Json(string text) => "\"" + JsonEncodedText.Encode(text, JavaScriptEncoder.UnsafeRelaxedJsonEscaping) + "\"";

    public static string Time(int second) => $"2026-11-25T10:00:{second:00}.000Z";

    private static string Assistant(string content, int second) =>
        $$"""{"type":"assistant","message":{"model":"{{Model}}","role":"assistant","content":[{{content}}]},"timestamp":"{{Time(second)}}"}""" + "\n";

    private static string ToolUse(string name, string input) =>
        $$"""{"type":"tool_use","id":"toolu_1","name":"{{name}}","input":{{input}}}""";
}
