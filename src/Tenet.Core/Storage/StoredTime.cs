using System.Globalization;

namespace Tenet.Core.Storage;

/// <summary>Timestamps as stored in the database: ISO 8601 text in UTC, "O" format (SPEC.md §5.7).</summary>
internal static class StoredTime
{
    private const string Format = "O";

    public static string ToText(DateTimeOffset time) =>
        time.ToUniversalTime().ToString(Format, CultureInfo.InvariantCulture);

    public static DateTimeOffset FromText(string text) =>
        DateTimeOffset.ParseExact(text, Format, CultureInfo.InvariantCulture, DateTimeStyles.None);
}
