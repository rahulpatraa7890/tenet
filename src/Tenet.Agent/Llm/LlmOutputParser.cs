using System.Text.Json;

namespace Tenet.Agent.Llm;

/// <summary>
/// Turns a reply into the call's typed record and validates it (R-LLM-2): the whole reply, or the one JSON object
/// inside a Markdown code fence, must parse as the record and pass the call's validation; anything else is invalid.
/// </summary>
internal static class LlmOutputParser
{
    private const string Fence = "```";

    /// <summary>The JSON text the reply holds, without a surrounding code fence.</summary>
    public static string JsonText(string reply)
    {
        var text = reply.Trim();
        if (!text.StartsWith(Fence, StringComparison.Ordinal) || !text.EndsWith(Fence, StringComparison.Ordinal) || text.Length < 2 * Fence.Length)
        {
            return text;
        }

        var inner = text[Fence.Length..^Fence.Length];
        var firstLineEnd = inner.IndexOf('\n', StringComparison.Ordinal);
        return (firstLineEnd < 0 ? inner : inner[(firstLineEnd + 1)..]).Trim();
    }

    /// <summary>The validated record, or null when <paramref name="json"/> is not a valid output of <paramref name="call"/>.</summary>
    public static T? Parse<T>(string json, LlmCall<T> call)
        where T : class
    {
        T? output;
        try
        {
            output = JsonSerializer.Deserialize(json, call.Output);
        }
        catch (JsonException)
        {
            return null;
        }

        return output is not null && call.IsValid(output) ? output : null;
    }
}
