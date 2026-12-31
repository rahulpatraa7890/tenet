using System.Text.Json;
using Tenet.Core.Hooks;

namespace Tenet.Hooks.ClaudeCode;

/// <summary>
/// Reads the file edit a Claude Code PostToolUse payload reports (SPEC.md §3.2, §7.8 step 3; DECISIONS W4-d T4.6 (1)). Only
/// the <c>Edit</c> and <c>Write</c> tools edit files. The file is <c>tool_input.file_path</c>, fully qualified, with no NUL character (review F2). A
/// <c>Write</c> with <c>tool_response.type: create</c> wrote the whole file; an <c>Edit</c>, and a <c>Write</c> with
/// <c>type: update</c>, wrote the <c>+</c> lines of the <c>tool_response.structuredPatch</c> hunks, counted on the new
/// side from each hunk's <c>newStart</c>: the hunks carry up to three context lines on each side (live capture, Claude
/// Code 2.1.347, T4.6), which the edit did not write. Anything else is <see cref="HookEdit.Unreadable"/>, never the whole file.
/// </summary>
internal static class ClaudeCodeEditReader
{
    private const string EditTool = "Edit";
    private const string WriteTool = "Write";

    /// <summary>The edit <paramref name="root"/> reports, or null when its tool does not edit files.</summary>
    public static HookEdit? Read(JsonElement root)
    {
        var tool = TextOf(root, "tool_name");
        if (tool is not (EditTool or WriteTool))
        {
            return null;
        }

        if (!root.TryGetProperty("tool_input", out var input) || input.ValueKind != JsonValueKind.Object
            || TextOf(input, "file_path") is not { } filePath || filePath.Contains('\0', StringComparison.Ordinal) || !Path.IsPathFullyQualified(filePath)
            || !root.TryGetProperty("tool_response", out var response) || response.ValueKind != JsonValueKind.Object)
        {
            return HookEdit.Unreadable;
        }

        var fullPath = Path.GetFullPath(filePath);
        if (tool == WriteTool)
        {
            var type = TextOf(response, "type");
            if (type == "create")
            {
                return HookEdit.WholeFile(fullPath);
            }

            if (type != "update")
            {
                return HookEdit.Unreadable;
            }
        }

        return response.TryGetProperty("structuredPatch", out var patch) && WrittenLines(patch) is { } lines
            ? HookEdit.Lines(fullPath, lines)
            : HookEdit.Unreadable;
    }

    // The new-side lines the patch's `+` lines are on, or null when the patch is not an array of well-formed hunks.
    private static List<int>? WrittenLines(JsonElement patch)
    {
        if (patch.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var written = new List<int>();
        foreach (var hunk in patch.EnumerateArray())
        {
            if (hunk.ValueKind != JsonValueKind.Object
                || !TryGetCount(hunk, "newStart", out var newStart)
                || !TryGetCount(hunk, "newLines", out var newLines)
                || (newLines > 0 && (newStart < 1 || newStart > int.MaxValue - newLines))
                || !hunk.TryGetProperty("lines", out var lines) || lines.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            var newSide = 0;
            foreach (var line in lines.EnumerateArray())
            {
                var text = line.ValueKind == JsonValueKind.String ? StringOf(line) : null;
                switch (text is { Length: > 0 } ? text[0] : '\0')
                {
                    case '+':
                        written.Add(newStart + newSide);
                        newSide++;
                        break;
                    case ' ':
                        newSide++;
                        break;
                    case '-' or '\\':
                        break;
                    default:
                        return null;
                }
            }

            if (newSide != newLines)
            {
                return null;
            }
        }

        return written;
    }

    private static bool TryGetCount(JsonElement hunk, string name, out int count)
    {
        count = 0;
        return hunk.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out count) && count >= 0;
    }

    private static string? TextOf(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && StringOf(value) is { } text
            && !string.IsNullOrWhiteSpace(text)
            ? text
            : null;

    // Invalid UTF-8 or a lone surrogate escape: JsonDocument accepted the bytes, but they are not text.
    private static string? StringOf(JsonElement value)
    {
        try
        {
            return value.GetString();
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }
}
