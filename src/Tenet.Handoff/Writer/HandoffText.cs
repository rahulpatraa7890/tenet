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
/// item (counted on the escaped text, cut only between whole escapes and never inside a surrogate pair), and the whole file at most 64 KiB of UTF-8, the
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

    // The shortest tool word a session can have (ColumnValues.AiTool: "claude-code", "cursor").
    private const string ShortestToolWord = "cursor";

    // The smallest value a field can have: one character, shorter than the three bytes of NoData.
    private const string SmallestValue = "x";

    /// <summary>
    /// The most sections the file can hold: even the smallest section (a one-character session id, model and field, and the
    /// shortest tool word) does not fit more often than this in <see cref="MaxBytes"/>, so the writer reads no more rows
    /// (T5.4 review; DECISIONS T5.4-a4, owner 2026-12-18).
    /// </summary>
    public static readonly int MaxSections = MaxBytes / Encoding.UTF8.GetByteCount(Section(
        SmallestValue, ShortestToolWord, SmallestValue, DateTimeOffset.UnixEpoch,
        SmallestValue, SmallestValue, SmallestValue, SmallestValue, SmallestValue));

    /// <summary>
    /// The file for <paramref name="sections"/>, given newest first: as many of the newest as fit in <see cref="MaxBytes"/>;
    /// with none, <c># Handoff</c> and <c>No session in the last 7 days.</c> The sections are read one at a time and no
    /// further once the file is full.
    /// </summary>
    public static string Render(IEnumerable<HandoffSection> sections)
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

    private static string Section(HandoffSection section) => Section(
        Item(section.SessionId) ?? NoData,
        Item(section.Tool) ?? NoData,
        Item(section.Model.Value) ?? UnknownModel,
        section.UpdatedAt,
        Single(section.Task),
        List(section.Done, MaxDoneItems),
        Single(section.NextStep),
        List(section.HalfDoneFiles, MaxFiles),
        List(section.RejectedApproaches, int.MaxValue));

    // The lines are joined with "\n" here, never taken from this source file, whose line breaks depend on the checkout.
    // Every value is already escaped and capped.
    private static string Section(
        string sessionId, string tool, string model, DateTimeOffset updatedAt, string task, string done, string next, string files, string rejected) =>
        new StringBuilder()
            .Append("## Session ").Append(sessionId)
            .Append(" — ").Append(tool)
            .Append(" / ").Append(model)
            .Append(" — updated ").Append(updatedAt.UtcDateTime.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture)).Append('\n')
            .Append("**Task:** ").Append(task).Append('\n')
            .Append("**Done:** ").Append(done).Append('\n')
            .Append("**Next step:** ").Append(next).Append('\n')
            .Append("**Half-done files:** ").Append(files).Append('\n')
            .Append("**Rejected approaches:** ").Append(rejected).Append('\n')
            .Append("**Warnings for ").Append(model).Append(":** ").Append(NoData).Append('\n')
            .ToString();

    private static string Single(Redacted<string>? value) => value is null ? NoData : Item(value.Value) ?? NoData;

    private static string List(IReadOnlyList<Redacted<string>> values, int max)
    {
        var items = values.Select(value => Item(value.Value)).OfType<string>().Take(max).ToList();
        return items.Count == 0 ? NoData : string.Join("; ", items);
    }

    // One field value on one line, escaped and capped; null when it is blank (no data). Each character is escaped on its
    // own and kept only when its whole escape still fits in MaxItemLength, so the cut never ends inside an escape, inside
    // the " ⏎ " of a line break or between the halves of a surrogate pair (DECISIONS T5.4-a2).
    private static string? Item(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var oneLine = value.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        var item = new StringBuilder(Math.Min(oneLine.Length, MaxItemLength));
        foreach (var rune in oneLine.EnumerateRunes())
        {
            var unit = rune.Value == '\n' ? LineBreak : TerminalText.Escape(rune.ToString());
            if (item.Length + unit.Length > MaxItemLength)
            {
                break;
            }

            item.Append(unit);
        }

        return item.ToString();
    }
}
