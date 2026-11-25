using System.Text.Json;

namespace Tenet.Capture.ClaudeCode;

/// <summary>
/// Reads JSON text that <see cref="JsonDocument"/> accepted but may not be able to turn into a .NET string: invalid
/// UTF-8 or a lone surrogate escape. Such text gives null, which makes its line malformed (FR-3). Only the decoding
/// failure is caught; using an element of the wrong kind is a bug and still throws.
/// </summary>
internal static class JsonText
{
    /// <summary>The value of a string element, or null when it cannot be decoded.</summary>
    public static string? StringOf(JsonElement value)
    {
        try
        {
            return value.GetString();
        }
        catch (InvalidOperationException) when (value.ValueKind == JsonValueKind.String)
        {
            return null;
        }
    }

    /// <summary>
    /// Looks up a property of an object. A property name that cannot be decoded makes the lookup fail as if the property
    /// were absent; Claude Code writes fixed ASCII names, so this happens only in a corrupted line.
    /// </summary>
    public static bool TryGetProperty(JsonElement element, string name, out JsonElement value)
    {
        try
        {
            return element.TryGetProperty(name, out value);
        }
        catch (InvalidOperationException) when (element.ValueKind == JsonValueKind.Object)
        {
            value = default;
            return false;
        }
    }

    /// <summary>The element as raw JSON text, or null when it cannot be decoded.</summary>
    public static string? RawTextOf(JsonElement value)
    {
        try
        {
            return value.GetRawText();
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }
}
