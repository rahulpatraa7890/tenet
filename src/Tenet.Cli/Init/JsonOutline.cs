using System.Text.Json;
using Tenet.Core.Results;

namespace Tenet.Cli.Init;

/// <summary>
/// The shape of a JSON hook config with the byte position of every node, so Tenet can insert its entries into the text
/// without rewriting it: the formatting, order and every other byte stay as they were. Comments are allowed and kept
/// (some tools accept them); trailing commas are not, because an insertion after one would break the file.
/// </summary>
internal static class JsonOutline
{
    private static readonly JsonReaderOptions Options = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = false };

    /// <summary>
    /// The root node of the UTF-8 JSON in <paramref name="utf8"/>, starting at <paramref name="offset"/> (after a byte order
    /// mark). A failure's message is the reason only, for the caller to place in its own sentence.
    /// </summary>
    public static Result<JsonOutlineNode> Parse(ReadOnlySpan<byte> utf8, int offset)
    {
        try
        {
            var reader = new Utf8JsonReader(utf8[offset..], Options);
            if (!reader.Read())
            {
                return Invalid("it is empty");
            }

            var root = ReadNode(ref reader, offset);
            return reader.Read() ? Invalid("it has text after the JSON value") : Result<JsonOutlineNode>.Success(root);
        }
        catch (JsonException exception)
        {
            return Invalid($"it is not valid JSON (line {exception.LineNumber + 1})");
        }
    }

    // The reader stands on the node's first token; it is left on the node's last token.
    private static JsonOutlineNode ReadNode(ref Utf8JsonReader reader, int offset)
    {
        var start = offset + (int)reader.TokenStartIndex;
        switch (reader.TokenType)
        {
            case JsonTokenType.StartObject:
                var members = new List<JsonOutlineMember>();
                while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
                {
                    var nameStart = offset + (int)reader.TokenStartIndex;
                    var name = reader.GetString()!;
                    reader.Read();
                    members.Add(new JsonOutlineMember(name, nameStart, ReadNode(ref reader, offset)));
                }

                return new JsonOutlineObject(start, offset + (int)reader.BytesConsumed, members);
            case JsonTokenType.StartArray:
                var items = new List<JsonOutlineNode>();
                while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                {
                    items.Add(ReadNode(ref reader, offset));
                }

                return new JsonOutlineArray(start, offset + (int)reader.BytesConsumed, items);
            default:
                var isString = reader.TokenType == JsonTokenType.String;
                return new JsonOutlineValue(
                    start,
                    offset + (int)reader.BytesConsumed,
                    isString ? reader.GetString() : null,
                    isString ? null : System.Text.Encoding.UTF8.GetString(reader.ValueSpan));
        }
    }

    private static Result<JsonOutlineNode> Invalid(string reason) =>
        Result<JsonOutlineNode>.Failure(new Error(ErrorCode.FileNotEditable, reason));
}
