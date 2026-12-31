using System.Text.Json;

namespace Tenet.Handoff.State;

/// <summary>
/// The agent's todo list in the input of a Claude Code <c>TodoWrite</c> call, <c>{todos: [{content, status, activeForm}]}</c>,
/// which holds the whole list each time (SPEC.md §7.10; DECISIONS P5-3 a, h).
/// </summary>
internal static class TodoList
{
    /// <summary>The tool whose newest call is the todo list.</summary>
    public const string ToolName = "TodoWrite";

    private const string Completed = "completed";

    /// <summary>
    /// The <c>content</c> of the completed items in list order, and of the first item that is not completed; blank
    /// contents are skipped. Null when the input is not that shape: not JSON, no <c>todos</c> array, or any item that is
    /// not an object with a string <c>content</c> and a string <c>status</c>.
    /// </summary>
    public static (IReadOnlyList<string> Done, string? Next)? Read(string inputJson)
    {
        try
        {
            using var document = JsonDocument.Parse(inputJson);
            return Read(document.RootElement);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static (IReadOnlyList<string> Done, string? Next)? Read(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("todos", out var todos)
            || todos.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var done = new List<string>();
        string? next = null;
        foreach (var item in todos.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object
                || !item.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.String
                || !item.TryGetProperty("status", out var status) || status.ValueKind != JsonValueKind.String)
            {
                return null;
            }

            var text = content.GetString()!;
            if (string.IsNullOrWhiteSpace(text))
            {
                continue;
            }

            if (status.ValueEquals(Completed))
            {
                done.Add(text);
            }
            else
            {
                next ??= text;
            }
        }

        return (done, next);
    }
}
