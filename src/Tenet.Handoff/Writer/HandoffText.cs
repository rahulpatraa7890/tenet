using System.Globalization;
using System.Text;
using Tenet.Core.Redaction;
using Tenet.Core.Text;

namespace Tenet.Handoff.Writer;

/// <summary>
/// The text of <c>.tenet/HANDOFF.md</c> (SPEC.md §5.6, §7.10; DECISIONS W4-f T5.4-2, T5.4-3, T5.4-5), also printed by
/// <c>tenet handoff</c>. The task, todo items, file names and chat statements are repository or model text, and the next
/// model reads this file, so every field (also the session id and the model in the header) is written on one line: CR
/// and LF become <c> ⏎ </c>, every other control character and DEL is written as <c>\xHH</c>, and every format character,
/// U+2028 and U+2029 as <c>\u{XXXX}</c>, as <c>doctor</c> prints repository text (§7.14). No line can then start with
/// anything but the fixed labels. Lists are joined with <c>; </c>. Caps: 20 done items, 50 files, 300 characters per
/// item (counted on the escaped text, a surrogate pair never split), and the whole file at most 64 KiB of UTF-8, the
/// oldest sessions dropped first. Until T5.5 each section ends with an empty warnings line for its model.
/// </summary>
public static class HandoffText
{
    /// <summary>The largest file, in UTF-8 bytes (DECISIONS W4-f T5.4-3).</summary>
    public const int MaxBytes = 64 * 1024;

    /// <summary>The most characters of one item, after escaping.</summary>
    public const int MaxItemLength = 300;

    /// <summary>The most done items written per session.</summary>
    public const int MaxDoneItems = 20;

    /// <summary>The most half-done files written per session.</summary>
    public const int MaxFiles = 50;

    private const string Header = "# Handoff\n";
    private const string NoSession = Header + "No session in the last 7 days.\n";
    private const string NoData = "—";
    private const string LineBreak = " ⏎ ";
    private const string UnknownModel = "unknown";

    /// <summary>
    /// The file for <paramref name="sections"/>, given newest first: as many of the newest as fit in <see cref="MaxBytes"/>;
    /// with none, <c># Handoff</c> and <c>No session in the last 7 days.</c>
    /// </summary>
    public static string Render(IReadOnlyList<HandoffSection> sections)
    {
        ArgumentNullException.ThrowIfNull(sections);
        var text = new StringBuilder(Header);
        var bytes = Encoding.UTF8.GetByteCount(Header);
        var written = 0;
        foreach (var section in sections)
        {
            var part = Section(section);
            var partBytes = Encoding.UTF8.GetByteCount(part);
            if (bytes + partBytes > MaxBytes)
            {
                // Newest first: this section and every older one are dropped.
                break;
            }

            text.Append(part);
            bytes += partBytes;
            written++;
        }

        return written == 0 ? NoSession : text.ToString();
    }

    // The lines are joined with "\n" here, never taken from this source file, whose line breaks depend on the checkout.
    private static string Section(HandoffSection section)
    {
        var model = Item(section.Model.Value) ?? UnknownModel;
        var updated = section.UpdatedAt.UtcDateTime.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture);
        return new StringBuilder()
            .Append("## Session ").Append(Item(section.SessionId) ?? NoData)
            .Append(" — ").Append(Item(section.Tool) ?? NoData)
            .Append(" / ").Append(model)
            .Append(" — updated ").Append(updated).Append('\n')
            .Append("**Task:** ").Append(Single(section.Task)).Append('\n')
            .Append("**Done:** ").Append(List(section.Done, MaxDoneItems)).Append('\n')
            .Append("**Next step:** ").Append(Single(section.NextStep)).Append('\n')
            .Append("**Half-done files:** ").Append(List(section.HalfDoneFiles, MaxFiles)).Append('\n')
            .Append("**Rejected approaches:** ").Append(List(section.RejectedApproaches, int.MaxValue)).Append('\n')
            .Append("**Warnings for ").Append(model).Append(":** ").Append(NoData).Append('\n')
            .ToString();
    }

    private static string Single(Redacted<string>? value) => value is null ? NoData : Item(value.Value) ?? NoData;

    private static string List(IReadOnlyList<Redacted<string>> values, int max)
    {
        var items = values.Select(value => Item(value.Value)).OfType<string>().Take(max).ToList();
        return items.Count == 0 ? NoData : string.Join("; ", items);
    }

    // One field value on one line, escaped and capped; null when it is blank (no data).
    private static string? Item(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var oneLine = value.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Replace("\n", LineBreak, StringComparison.Ordinal);
        var escaped = TerminalText.Escape(oneLine);
        if (escaped.Length <= MaxItemLength)
        {
            return escaped;
        }

        var cut = char.IsHighSurrogate(escaped[MaxItemLength - 1]) ? MaxItemLength - 1 : MaxItemLength;
        return escaped[..cut];
    }
}
