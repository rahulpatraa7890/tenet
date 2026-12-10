using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Tenet.Capture.Tests.Ingest;

/// <summary>Synthetic Claude Code transcript lines (the shapes of tests/fixtures/claude-code), each ending in <c>\n</c>.</summary>
internal static class TranscriptLines
{
    public const string Model = "claude-haiku-5-5";

    public static string User(string text, int second = 0) =>
        $$"""{"type":"user","message":{"role":"user","content":{{Json(text)}}},"timestamp":"{{Time(second)}}"}""" + "\n";

    public static string Edit(string file, string oldText, string newText, int second = 0) =>
        Assistant(ToolUse("Edit", $$"""{"file_path":{{Json(file)}},"old_string":{{Json(oldText)}},"new_string":{{Json(newText)}}}"""), second);

    public static string ReplaceAllEdit(string file, string oldText, string newText, int second = 0) =>
        Assistant(
            ToolUse("Edit", $$"""{"file_path":{{Json(file)}},"old_string":{{Json(oldText)}},"new_string":{{Json(newText)}},"replace_all":true}"""),
            second);

    public static string Write(string file, string content, int second = 0) =>
        Assistant(ToolUse("Write", $$"""{"file_path":{{Json(file)}},"content":{{Json(content)}}}"""), second);

    public static string Bash(string command, int second = 0) =>
        Assistant(ToolUse("Bash", $$"""{"command":{{Json(command)}}}"""), second);

    /// <summary>One line with two items: a text reply, then an edit.</summary>
    public static string ReplyThenEdit(string reply, string file, string oldText, string newText, int second = 0) =>
        Assistant(
            $$"""{"type":"text","text":{{Json(reply)}}},"""
            + ToolUse("Edit", $$"""{"file_path":{{Json(file)}},"old_string":{{Json(oldText)}},"new_string":{{Json(newText)}}}"""),
            second);

    public static byte[] Bytes(params string[] lines) => Encoding.UTF8.GetBytes(string.Concat(lines));

    private static string Assistant(string content, int second) =>
        $$"""{"type":"assistant","message":{"model":"{{Model}}","role":"assistant","content":[{{content}}]},"timestamp":"{{Time(second)}}"}""" + "\n";

    private static string ToolUse(string name, string input) =>
        $$"""{"type":"tool_use","id":"toolu_1","name":"{{name}}","input":{{input}}}""";

    private static string Time(int second) => $"2026-11-25T10:00:{second:00}.000Z";

    private static string Json(string text) => "\"" + JsonEncodedText.Encode(text, JavaScriptEncoder.UnsafeRelaxedJsonEscaping) + "\"";
}
