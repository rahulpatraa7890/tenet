using Tenet.Core.Results;

namespace Tenet.Handoff.AgentsBlock;

/// <summary>
/// The managed block of <c>AGENTS.md</c> (SPEC.md §5.5): its text, and how it goes into the file. Only the text between
/// the markers is ever changed; the markers are public contract (R-VER-2).
/// </summary>
public static class AgentsBlockText
{
    /// <summary>The first line of the block.</summary>
    public const string Begin = "<!-- tenet:begin (generated; do not edit by hand) -->";

    /// <summary>The last line of the block.</summary>
    public const string End = "<!-- tenet:end -->";

    private const string BeginPrefix = "<!-- tenet:begin";

    /// <summary>The block listing <paramref name="rules"/> (rules in <c>warn</c> or <c>block</c> mode), with <paramref name="lineBreak"/> between lines.</summary>
    public static string Render(IReadOnlyList<AgentsBlockRule> rules, string lineBreak)
    {
        ArgumentNullException.ThrowIfNull(rules);
        string[] lines =
        [
            Begin,
            "## Project rules (enforced by Tenet)",
            .. rules.Select(rule => $"- [{rule.Id}] {rule.Summary}"),
            "",
            "Messages that start with `tenet:` come from this project's own rule checker. They report the rules above; fix the code they point to.",
            "",
            "Current progress for a new session: .tenet/HANDOFF.md",
            End,
        ];
        return string.Join(lineBreak, lines);
    }

    /// <summary>
    /// <paramref name="existing"/> (null when there is no file) with <paramref name="block"/> in place of the block between
    /// the markers, or appended after a blank line when there is none. A file with only one of the two markers is refused,
    /// because Tenet cannot tell where its block ends.
    /// </summary>
    public static Result<string> Merge(string? existing, string block, string lineBreak)
    {
        if (existing is null)
        {
            return Result<string>.Success(block + lineBreak);
        }

        var begin = LineStartingWith(existing, BeginPrefix);
        var end = LineStartingWith(existing, End);
        if (begin >= 0 && end > begin)
        {
            return Result<string>.Success(string.Concat(existing.AsSpan(0, begin), block, existing.AsSpan(end + End.Length)));
        }

        if (begin >= 0 || end >= 0)
        {
            return Result<string>.Failure(new Error(
                ErrorCode.FileNotEditable, "AGENTS.md was not changed: it has only one of Tenet's block markers. Fix or remove the marker by hand."));
        }

        var separator = existing.Length == 0 ? "" : existing.EndsWith('\n') ? lineBreak : lineBreak + lineBreak;
        return Result<string>.Success(existing + separator + block + lineBreak);
    }

    /// <summary>
    /// <paramref name="existing"/> without the block (<c>tenet uninstall</c>, SPEC.md §7.15): the text from the start of
    /// the first line that begins with the begin marker to the end of the end-marker text on the first line that begins
    /// with the end marker (which must come after it), plus <paramref name="lineBreak"/> when it follows right there, and
    /// the blank line <see cref="Merge"/> put before a block it appended at the end. Anything after the end marker on its
    /// line is kept.
    /// A file without the block is returned as it is; a file with only one of the two markers is refused.
    /// </summary>
    public static Result<string> Remove(string existing, string lineBreak)
    {
        ArgumentNullException.ThrowIfNull(existing);
        var begin = LineStartingWith(existing, BeginPrefix);
        var end = LineStartingWith(existing, End);
        if (begin < 0 && end < 0)
        {
            return Result<string>.Success(existing);
        }

        if (end < begin || begin < 0)
        {
            return Result<string>.Failure(new Error(
                ErrorCode.FileNotEditable, "AGENTS.md was not changed: it has only one of Tenet's block markers. Remove Tenet's block by hand."));
        }

        var before = existing[..begin];
        var after = existing[(end + End.Length)..];
        after = after.StartsWith(lineBreak, StringComparison.Ordinal) ? after[lineBreak.Length..] : after;
        if (after.Length == 0 && before.EndsWith(lineBreak + lineBreak, StringComparison.Ordinal))
        {
            before = before[..^lineBreak.Length];
        }

        return Result<string>.Success(before + after);
    }

    private static int LineStartingWith(string text, string prefix)
    {
        for (var index = text.IndexOf(prefix, StringComparison.Ordinal); index >= 0; index = text.IndexOf(prefix, index + 1, StringComparison.Ordinal))
        {
            if (index == 0 || text[index - 1] == '\n')
            {
                return index;
            }
        }

        return -1;
    }
}
