using Tenet.Core.Results;

namespace Tenet.Handoff.AgentsBlock;

/// <summary>
/// The managed block of <c>AGENTS.md</c> (SPEC.md §5.5): its text, and how it goes into the file. Only the text between
/// the markers is ever changed; the markers are public contract (R-VER-2). A marker counts only at the start of a line
/// (after a byte order mark on the first line); a file in which either marker starts more than one line, that has only
/// one of them, or the end before the begin, is refused, because Tenet cannot tell which text is its block (DECISIONS
/// P3-10 b).
/// </summary>
public static class AgentsBlockText
{
    /// <summary>The first line of the block.</summary>
    public const string Begin = "<!-- tenet:begin (generated; do not edit by hand) -->";

    /// <summary>The last line of the block.</summary>
    public const string End = "<!-- tenet:end -->";

    private const string BeginPrefix = "<!-- tenet:begin";
    private const char ByteOrderMark = '\uFEFF';

    // Characters a reader may take for the end of a line; a summary holding one could end the block early.
    private static readonly char[] LineBreaks = ['\n', '\r', '\u0085', '\u2028', '\u2029'];

    /// <summary>
    /// The block listing <paramref name="rules"/> in the order given, with <paramref name="lineBreak"/> between lines. A
    /// summary with a line break is a bug (rule files refuse one, DECISIONS P3-1), so it throws.
    /// </summary>
    public static string Render(IReadOnlyList<AgentsBlockRule> rules, string lineBreak)
    {
        ArgumentNullException.ThrowIfNull(rules);
        if (rules.FirstOrDefault(rule => rule.Id.IndexOfAny(LineBreaks) >= 0 || rule.Summary.IndexOfAny(LineBreaks) >= 0) is not null)
        {
            throw new ArgumentException("A rule has a line break in its id or summary.", nameof(rules));
        }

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
    /// the markers, or appended after a blank line when there is none (<c>tenet init</c>).
    /// </summary>
    public static Result<string> Merge(string? existing, string block, string lineBreak)
    {
        if (existing is null)
        {
            return Result<string>.Success(block + lineBreak);
        }

        var found = Find(existing, "Fix or remove the markers by hand.");
        if (!found.IsSuccess)
        {
            return Result<string>.Failure(found.Error);
        }

        if (found.Value is { } span)
        {
            return Result<string>.Success(Splice(existing, span, block));
        }

        var separator = existing.Length == 0 ? "" : existing.EndsWith('\n') ? lineBreak : lineBreak + lineBreak;
        return Result<string>.Success(existing + separator + block + lineBreak);
    }

    /// <summary>
    /// <paramref name="existing"/> with <paramref name="block"/> in place of the block between the markers, or null when
    /// it has no block: outside <c>tenet init</c> the block is only ever updated, never added (DECISIONS P3-10 a).
    /// </summary>
    public static Result<string?> Replace(string existing, string block)
    {
        ArgumentNullException.ThrowIfNull(existing);
        var found = Find(existing, "Fix or remove the markers by hand.");
        if (!found.IsSuccess)
        {
            return Result<string?>.Failure(found.Error);
        }

        return Result<string?>.Success(found.Value is { } span ? Splice(existing, span, block) : null);
    }

    /// <summary>
    /// <paramref name="existing"/> without the block (<c>tenet uninstall</c>, SPEC.md §7.15): the text from the start of
    /// the begin-marker line to the end of the end-marker text (anything after it on its line is kept), plus
    /// <paramref name="lineBreak"/> when it follows right there, and the blank line <see cref="Merge"/> put before a block
    /// it appended at the end. A file without the block is returned as it is.
    /// </summary>
    public static Result<string> Remove(string existing, string lineBreak)
    {
        ArgumentNullException.ThrowIfNull(existing);
        var found = Find(existing, "Remove Tenet's block by hand.");
        if (!found.IsSuccess)
        {
            return Result<string>.Failure(found.Error);
        }

        if (found.Value is not { } span)
        {
            return Result<string>.Success(existing);
        }

        var before = existing[..span.Begin];
        var after = existing[(span.End + End.Length)..];
        after = after.StartsWith(lineBreak, StringComparison.Ordinal) ? after[lineBreak.Length..] : after;
        if (after.Length == 0 && before.EndsWith(lineBreak + lineBreak, StringComparison.Ordinal))
        {
            before = before[..^lineBreak.Length];
        }

        return Result<string>.Success(before + after);
    }

    // The block's begin and end positions, null when there is no marker at all, or why the file cannot be edited.
    private static Result<(int Begin, int End)?> Find(string text, string hint)
    {
        var begins = LinesStartingWith(text, BeginPrefix);
        var ends = LinesStartingWith(text, End);
        if (begins.Count == 0 && ends.Count == 0)
        {
            return Result<(int Begin, int End)?>.Success(null);
        }

        var problem = begins.Count > 1 || ends.Count > 1 ? "Tenet's block markers appear more than once"
            : begins.Count == 0 || ends.Count == 0 ? "it has only one of Tenet's block markers"
            : ends[0] < begins[0] ? "Tenet's block markers are in the wrong order"
            : null;
        return problem is null
            ? Result<(int Begin, int End)?>.Success((begins[0], ends[0]))
            : Result<(int Begin, int End)?>.Failure(new Error(ErrorCode.FileNotEditable, $"AGENTS.md was not changed: {problem}. {hint}"));
    }

    private static string Splice(string existing, (int Begin, int End) span, string block) =>
        string.Concat(existing.AsSpan(0, span.Begin), block, existing.AsSpan(span.End + End.Length));

    private static List<int> LinesStartingWith(string text, string prefix)
    {
        var found = new List<int>();
        for (var index = text.IndexOf(prefix, StringComparison.Ordinal); index >= 0; index = text.IndexOf(prefix, index + 1, StringComparison.Ordinal))
        {
            if (index == 0 || text[index - 1] == '\n' || (index == 1 && text[0] == ByteOrderMark))
            {
                found.Add(index);
            }
        }

        return found;
    }
}
