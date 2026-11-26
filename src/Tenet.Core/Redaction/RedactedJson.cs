using System.Buffers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Tenet.Core.Redaction;

/// <summary>
/// Builds a JSON object only from <see cref="Redacted{T}"/> fields and returns it as <see cref="Redacted{T}"/> without
/// redacting it a second time (SPEC.md §6, §7.1 step 6; owner decision 2026-11-26). A second pass over the finished
/// JSON could match across field borders and corrupt it. Field names are fixed by the calling code, never data. Written
/// with <see cref="Utf8JsonWriter"/>, so no reflection (R-AOT-3).
/// </summary>
public sealed class RedactedJson
{
    // Quotes, backslashes and control characters are still escaped; other characters stay readable in the database.
    private static readonly JsonWriterOptions Options = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private readonly List<(string Name, Redacted<string>? Value)> fields = [];

    /// <summary>Adds a field; a null value is written as JSON <c>null</c>. A name may be added only once.</summary>
    public RedactedJson Add(string name, Redacted<string>? value)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        if (fields.Exists(field => field.Name == name))
        {
            throw new ArgumentException($"The field '{name}' is already in this JSON object.", nameof(name));
        }

        fields.Add((name, value));
        return this;
    }

    /// <summary>The JSON object of the fields, in the order they were added.</summary>
    public Redacted<string> Build() => new(Write(json =>
    {
        json.WriteStartObject();
        foreach (var (name, value) in fields)
        {
            json.WriteString(name, value?.Value);
        }

        json.WriteEndObject();
    }));

    /// <summary>
    /// Redacts a JSON text, such as a tool's input, one string at a time: each property name and string value is
    /// decoded, redacted on its own and written back, so a secret is found in its own text, line breaks included,
    /// before JSON escapes them. Every other token is kept. A text that is not JSON, or holds a string that cannot be
    /// decoded, is redacted as it is.
    /// </summary>
    public static Redacted<string> RedactEachString(IRedactor redactor, string json)
    {
        ArgumentNullException.ThrowIfNull(redactor);
        ArgumentNullException.ThrowIfNull(json);

        try
        {
            return new(Write(writer => CopyRedacted(redactor, Encoding.UTF8.GetBytes(json), writer)));
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or ArgumentException)
        {
            return redactor.Redact(json);
        }
    }

    private static void CopyRedacted(IRedactor redactor, byte[] utf8, Utf8JsonWriter writer)
    {
        var reader = new Utf8JsonReader(utf8);
        while (reader.Read())
        {
            switch (reader.TokenType)
            {
                case JsonTokenType.PropertyName:
                    writer.WritePropertyName(redactor.Redact(reader.GetString()!).Value);
                    break;
                case JsonTokenType.String:
                    writer.WriteStringValue(redactor.Redact(reader.GetString()!).Value);
                    break;
                case JsonTokenType.StartObject:
                    writer.WriteStartObject();
                    break;
                case JsonTokenType.EndObject:
                    writer.WriteEndObject();
                    break;
                case JsonTokenType.StartArray:
                    writer.WriteStartArray();
                    break;
                case JsonTokenType.EndArray:
                    writer.WriteEndArray();
                    break;
                default:
                    // Numbers, true, false and null carry no text; they are copied byte for byte.
                    writer.WriteRawValue(reader.ValueSpan, skipInputValidation: true);
                    break;
            }
        }
    }

    private static string Write(Action<Utf8JsonWriter> write)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, Options))
        {
            write(writer);
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }
}
