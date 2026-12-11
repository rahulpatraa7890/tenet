using System.Buffers;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Tenet.Core.Results;
using YamlDotNet.RepresentationModel;

namespace Tenet.Checks.RuleFiles;

/// <summary>
/// Converts a validated rule object to the JSON tree a check engine receives (<c>RuleCheck.Rule</c>; DECISIONS P3-1 o,
/// P3-2), keeping each scalar's YAML type: <c>nthChild: 1</c> stays a number and <c>regex: "1"</c> a string. A number
/// JSON cannot hold (<c>.inf</c>, <c>.nan</c>, an integer outside 64 bits) is refused. No reflection (R-AOT-2).
/// </summary>
internal static partial class RuleObjectJson
{
    private const string NotANumber = "this number cannot be used: infinity, not-a-number and integers outside 64 bits are not allowed.";

    public static Result<JsonElement> ToJson(YamlNode rule, RuleFileLabel label)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            if (Write(rule, writer, label) is { } error)
            {
                return Result<JsonElement>.Failure(error);
            }
        }

        using var document = JsonDocument.Parse(buffer.WrittenMemory);
        return Result<JsonElement>.Success(document.RootElement.Clone());
    }

    private static Error? Write(YamlNode node, Utf8JsonWriter writer, RuleFileLabel label)
    {
        switch (node)
        {
            case YamlMappingNode mapping:
                writer.WriteStartObject();
                foreach (var (key, value) in mapping.Children)
                {
                    // The schema has already checked every key is a known scalar.
                    writer.WritePropertyName(((YamlScalarNode)key).Value!);
                    if (Write(value, writer, label) is { } error)
                    {
                        return error;
                    }
                }

                writer.WriteEndObject();
                return null;
            case YamlSequenceNode sequence:
                writer.WriteStartArray();
                foreach (var item in sequence.Children)
                {
                    if (Write(item, writer, label) is { } error)
                    {
                        return error;
                    }
                }

                writer.WriteEndArray();
                return null;
            default:
                return WriteScalar((YamlScalarNode)node, writer, label);
        }
    }

    private static Error? WriteScalar(YamlScalarNode scalar, Utf8JsonWriter writer, RuleFileLabel label)
    {
        var text = scalar.Value ?? string.Empty;
        switch (YamlScalars.KindOf(scalar))
        {
            case YamlScalarKind.Null:
                writer.WriteNullValue();
                return null;
            case YamlScalarKind.Boolean:
                writer.WriteBooleanValue(text[0] is 't' or 'T');
                return null;
            case YamlScalarKind.Integer:
                if (ParseInteger(text) is not { } integer)
                {
                    return label.InvalidAt(scalar.Start, NotANumber);
                }

                writer.WriteNumberValue(integer);
                return null;
            case YamlScalarKind.Float:
                return WriteFloat(scalar, text, writer, label);
            default:
                writer.WriteStringValue(text);
                return null;
        }
    }

    // A float already in JSON's number grammar keeps its exact text; any other (.5, +1.5, 1.) is written as its value.
    private static Error? WriteFloat(YamlScalarNode scalar, string text, Utf8JsonWriter writer, RuleFileLabel label)
    {
        if (JsonNumberPattern().IsMatch(text) && double.IsFinite(double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture)))
        {
            writer.WriteRawValue(text);
            return null;
        }

        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) || !double.IsFinite(value))
        {
            return label.InvalidAt(scalar.Start, NotANumber);
        }

        writer.WriteNumberValue(value);
        return null;
    }

    private static long? ParseInteger(string text)
    {
        if (text.StartsWith("0x", StringComparison.Ordinal))
        {
            return ulong.TryParse(text.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var hex) && hex <= long.MaxValue
                ? (long)hex
                : null;
        }

        if (text.StartsWith("0o", StringComparison.Ordinal))
        {
            long octal = 0;
            foreach (var digit in text.AsSpan(2))
            {
                if (octal > (long.MaxValue - (digit - '0')) / 8)
                {
                    return null;
                }

                octal = (octal * 8) + (digit - '0');
            }

            return octal;
        }

        return long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number) ? number : null;
    }

    [GeneratedRegex(@"\A-?(0|[1-9][0-9]*)(\.[0-9]+)?([eE][-+]?[0-9]+)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex JsonNumberPattern();
}
