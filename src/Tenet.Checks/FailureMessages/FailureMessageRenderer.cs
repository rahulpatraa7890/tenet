using System.Globalization;
using System.Text;
using Tenet.Core.Checks;
using Tenet.Core.Text;

namespace Tenet.Checks.FailureMessages;

/// <summary>
/// Renders the failure message of SPEC.md §4.3 for the model or for a developer (DECISIONS T4.4-a): a header, then one
/// whole block per violation in file, line and rule id order, at most 10 blocks, the whole text strictly under 8,000
/// UTF-16 code units; the violations left out are counted in one summary line.
/// </summary>
public sealed class FailureMessageRenderer : IFailureMessageRenderer
{
    private const int MaxBlocks = 10;
    private const int MaxLengthExclusive = 8000;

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

        if (audience == FailureAudience.Developer)
        {
            block.Append(CultureInfo.InvariantCulture, $"  False alarm? tenet wrong {item.ViolationId} --reason mismatch|not-wanted\n");
        }

        return block.ToString();
    }
}
