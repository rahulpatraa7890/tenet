using System.Globalization;
using System.Text;
using Tenet.Core.Checks;
using Tenet.Core.Text;

namespace Tenet.Checks.FailureMessages;

/// <summary>
/// Renders the failure message of SPEC.md §4.3 for the model or for a developer (DECISIONS T4.4-a): a header, then one
/// whole block per violation in file, line and rule id order, at most 10 blocks, the whole text strictly under 8,000
/// UTF-16 code units; the violations left out are counted in one summary line. A violation with a fix shows it under the
/// message as a <c>Fix:</c> line (SPEC.md §7.19 step 4), inside its block.
/// </summary>
public sealed class FailureMessageRenderer : IFailureMessageRenderer
{
    private const int MaxBlocks = 10;
    private const int MaxLengthExclusive = 8000;
    private const int MaxFixLines = 5;
    private const int MaxFixLength = 300;

    /// <inheritdoc />
    public string Render(IReadOnlyList<FailureMessageItem> items, FailureAudience audience)
    {
        ArgumentNullException.ThrowIfNull(items);
        if (items.Count == 0)
        {
            return string.Empty;
        }

        var ordered = items
            .OrderBy(item => item.File.Value, StringComparer.Ordinal)
            .ThenBy(item => item.Line)
            .ThenBy(item => item.RuleId, StringComparer.Ordinal)
            .ToList();

        var message = new StringBuilder(Header(ordered.Count));
        var shown = 0;
        while (shown < ordered.Count && shown < MaxBlocks)
        {
            var block = Block(ordered[shown], audience);
            var leftAfter = ordered.Count - shown - 1;
            var length = message.Length + block.Length + (leftAfter == 0 ? 0 : Summary(leftAfter).Length);
            if (length >= MaxLengthExclusive)
            {
                break;
            }

            message.Append(block);
            shown++;
        }

        if (shown < ordered.Count)
        {
            message.Append(Summary(ordered.Count - shown));
        }

        return message.ToString();
    }

    private static string Header(int count) =>
        count == 1 ? "tenet: 1 rule broken\n" : string.Create(CultureInfo.InvariantCulture, $"tenet: {count} rules broken\n");

    private static string Summary(int left) =>
        string.Create(CultureInfo.InvariantCulture, $"… and {left} more (run tenet check)\n");

    // The path comes from the repository, so it is escaped; the rule id and message cannot hold control characters
    // other than line feeds and tabs (SPEC.md §5.3). Trailing line feeds (a YAML block scalar ends with one) are dropped.
    private static string Block(FailureMessageItem item, FailureAudience audience)
    {
        var block = new StringBuilder();
        block.Append(CultureInfo.InvariantCulture, $"[{item.RuleId}] {TerminalText.Escape(item.File.Value)}:{item.Line}\n");
        foreach (var line in item.Message.Value.TrimEnd('\n').Split('\n'))
        {
            block.Append(line.Length == 0 ? "\n" : $"  {line}\n");
        }

        if (item.Fix is { } fix)
        {
            block.Append(FixLines(fix.Value));
        }

        if (audience == FailureAudience.Developer)
        {
            block.Append(CultureInfo.InvariantCulture, $"  False alarm? tenet wrong {item.ViolationId} --reason mismatch|not-wanted\n");
        }

        return block.ToString();
    }

    // The Fix line of SPEC.md §4.3 (DECISIONS W4-f T4.15-2). The replacement, already redacted, is repository code: it is
    // escaped as doctor escapes text, keeping only line feeds and tabs (a CRLF pair is first made one line feed, so only a
    // lone carriage return is escaped; DECISIONS T4.15-a9); then its first 5 lines are taken, then its first 300 UTF-16 code
    // units (a surrogate pair is never split), and an ellipsis marks a cut. The limits are applied here, not trusted to the
    // caller (R-SEC-12). An empty line stays empty, so no line ends in a space.
    private static string FixLines(string replacement)
    {
        var lines = replacement.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n').Select(line => string.Join('\t', line.Split('\t').Select(TerminalText.Escape))).ToList();
        var text = string.Join('\n', lines.Take(MaxFixLines));
        var cut = lines.Count > MaxFixLines;
        if (text.Length > MaxFixLength)
        {
            var length = char.IsHighSurrogate(text[MaxFixLength - 1]) ? MaxFixLength - 1 : MaxFixLength;
            text = text[..length];
            cut = true;
        }

        if (cut)
        {
            text += "…";
        }

        var shown = text.Split('\n');
        var block = new StringBuilder(shown[0].Length == 0 ? "  Fix:\n" : $"  Fix: {shown[0]}\n");
        foreach (var line in shown.Skip(1))
        {
            block.Append(line.Length == 0 ? "\n" : $"       {line}\n");
        }

        return block.ToString();
    }
}
