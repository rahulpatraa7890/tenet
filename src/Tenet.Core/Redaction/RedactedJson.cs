using System.Buffers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Tenet.Core.Redaction;

/// <summary>
/// Builds a JSON object only from <see cref="Redacted{T}"/> fields (and booleans, which carry no text) and returns it as
/// <see cref="Redacted{T}"/> without redacting it a second time (SPEC.md §6, §7.1 step 6; owner decision 2026-11-26).
/// A second pass over the finished JSON could match across field borders and corrupt it. Field names are fixed by the
/// calling code, never data. Written with <see cref="Utf8JsonWriter"/>, so no reflection (R-AOT-3).
/// </summary>
public sealed partial class RedactedJson
{
    // Quotes, backslashes and control characters are still escaped; other characters stay readable in the database.
    private static readonly JsonWriterOptions Options = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    // A field is a redacted text (Value; null is written as JSON null) or a boolean (Flag), which carries no text.
    private readonly List<(string Name, Redacted<string>? Value, bool? Flag)> fields = [];

    /// <summary>
    /// Adds a field; a null value is written as JSON <c>null</c>. The name is a fixed identifier of the calling code
    /// (<c>^[a-z][a-z_]{0,31}$</c>), never data, and may be added only once.
    /// </summary>
    public RedactedJson Add(string name, Redacted<string>? value) => AddField(name, value, null);

    /// <summary>
    /// Adds a boolean field, written as JSON <c>true</c> or <c>false</c> (DECISIONS P2-2c). A boolean carries no text,
    /// so there is nothing to redact. The name follows the same rules as for a text field.
    /// </summary>
    public RedactedJson Add(string name, bool value) => AddField(name, null, value);

    private RedactedJson AddField(string name, Redacted<string>? value, bool? flag)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (!FieldName().IsMatch(name))
        {
            throw new ArgumentException("A field name is a fixed identifier: a to z and _, at most 32 characters.", nameof(name));
        }

        if (fields.Exists(field => field.Name == name))
        {
            throw new ArgumentException($"The field '{name}' is already in this JSON object.", nameof(name));
        }

        fields.Add((name, value, flag));
        return this;
    }

    /// <summary>The JSON object of the fields, in the order they were added.</summary>
    public Redacted<string> Build() => new(Write(json =>
    {
        json.WriteStartObject();
        foreach (var (name, value, flag) in fields)
        {
            if (flag is { } boolean)
            {
                json.WriteBoolean(name, boolean);
            }
            else
            {
                json.WriteString(name, value?.Value);
            }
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

    // A string's name is the property it is the value of; a string in an array takes the array's name, so a list of
    // passwords is checked like one password (fail closed). Objects start without a name.
    private static void CopyRedacted(IRedactor redactor, byte[] utf8, Utf8JsonWriter writer)
    {
        var reader = new Utf8JsonReader(utf8);
        var containerNames = new Stack<string?>();
        string? propertyName = null;
        while (reader.Read())
        {
            var name = propertyName ?? (containerNames.TryPeek(out var arrayName) ? arrayName : null);
            propertyName = null;
            switch (reader.TokenType)
            {
                case JsonTokenType.PropertyName:
                    propertyName = redactor.Redact(reader.GetString()!).Value;
                    writer.WritePropertyName(propertyName);
                    break;
                case JsonTokenType.String:
                    writer.WriteStringValue(RedactValue(redactor, name, reader.GetString()!));
                    break;
                case JsonTokenType.StartObject:
                    containerNames.Push(null);
                    writer.WriteStartObject();
                    break;
                case JsonTokenType.StartArray:
                    containerNames.Push(name);
                    writer.WriteStartArray();
                    break;
                case JsonTokenType.EndObject:
                    containerNames.Pop();
                    writer.WriteEndObject();
                    break;
                case JsonTokenType.EndArray:
                    containerNames.Pop();
                    writer.WriteEndArray();
                    break;
                default:
                    // Numbers, true, false and null carry no text; they are copied byte for byte.
                    writer.WriteRawValue(reader.ValueSpan, skipInputValidation: true);
                    break;
            }
        }
    }

    /// <summary>
    /// A string value redacted on its own, so a secret on a line of its own is found although JSON escaped its line
    /// break. Then, when it has a name (its property, or for an array element the array's property), redacted again
    /// together with that name in the two forms the name-based kinds know (<c>name: "value"</c>, <c>NAME=value</c>), so
    /// <c>{"api_key": "…"}</c> or an env entry <c>DB_PASSWORD</c> is found. A secret found only with the name replaces
    /// the whole value with its marker (SPEC.md §6).
    /// </summary>
    private static string RedactValue(IRedactor redactor, string? name, string value)
    {
        var alone = redactor.Redact(value).Value;
        if (name is null)
        {
            return alone;
        }

        return MarkerFoundWithName(redactor, name + ": \"" + alone + "\"")
            ?? MarkerFoundWithName(redactor, name + "=" + alone)
            ?? alone;
    }

    // The marker of a secret the redactor finds in the combined text, or null when it finds none. The value ends the
    // text in both forms, so the last marker is the one in the value. Markers already in the value are not changed.
    private static string? MarkerFoundWithName(IRedactor redactor, string combined)
    {
        var redacted = redactor.Redact(combined).Value;
        if (redacted == combined)
        {
            return null;
        }

        var markers = RedactionMarker.Find(redacted);
        return markers.Count > 0
            ? redacted.Substring(markers[^1].Start, markers[^1].Length)
            : RedactionMarker.For(RedactionKind.Assignment);
    }

    // A fixed identifier: lowercase letters and underscores, starting with a letter, at most 32 characters.
    [GeneratedRegex(@"\A[a-z][a-z_]{0,31}\z", RegexOptions.CultureInvariant)]
    private static partial Regex FieldName();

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
