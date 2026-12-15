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

    // Characters a reader may take for the end of a line; a summary holding one could end the block early. Upstream,
    // RuleTextRules.OneLine (Tenet.Checks: no control character, which covers CR, LF and NEL, and no U+2028 or U+2029)
    // and RuleId.IsValid (a lowercase slug) keep them out of loaded rules; keep this list in step with those checks.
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

            // DECISIONS W4-f T4.6-3 (c): suppressions are the developer's; agent hooks also do not honour one the edit wrote.
            "Do not add tenet-ignore comments; ask the developer.",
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

    // The block's begin and end positions, null when there is no marker at all, or why the file cannot be edited. A bare
    // carriage return is refused first: some editors break lines there and this search does not, so a block behind one
    // would be missed and a second one added (T3.10 review). The message names lines, never text from the file.
    private static Result<(int Begin, int End)?> Find(string text, string hint)
    {
        if (HasBareCarriageReturn(text))
        {
            return Refused("it has a carriage return that is not followed by a line feed", hint);
        }

        var begins = LinesStartingWith(text, BeginPrefix, IsBeginMarkerEnd);
        var ends = LinesStartingWith(text, End, static (_, _) => true);
        if (begins.Count == 0 && ends.Count == 0)
        {
            return Result<(int Begin, int End)?>.Success(null);
        }

        var problem = begins.Count > 1 || ends.Count > 1 ? $"Tenet's block markers appear more than once ({Repeated(text, begins, ends)})"
            : begins.Count == 0 || ends.Count == 0 ? "it has only one of Tenet's block markers"
            : ends[0] < begins[0] ? "Tenet's block markers are in the wrong order"
            : null;
        return problem is null ? Result<(int Begin, int End)?>.Success((begins[0], ends[0])) : Refused(problem, hint);
    }

    private static Result<(int Begin, int End)?> Refused(string problem, string hint) =>
        Result<(int Begin, int End)?>.Failure(new Error(ErrorCode.FileNotEditable, $"AGENTS.md was not changed: {problem}. {hint}"));

    private static bool HasBareCarriageReturn(string text)
    {
        for (var index = text.IndexOf('\r'); index >= 0; index = text.IndexOf('\r', index + 1))
        {
            if (index + 1 == text.Length || text[index + 1] != '\n')
            {
                return true;
            }
        }

        return false;
    }

    // `<!-- tenet:begin` is a begin marker only when a space or `-->` follows, so `<!-- tenet:beginners -->` is user text.
    private static bool IsBeginMarkerEnd(string text, int after) =>
        after < text.Length && (text[after] == ' ' || string.CompareOrdinal(text, after, "-->", 0, 3) == 0);

    // "begin marker on lines 2, 5; end marker on lines 4, 7": the 1-based lines of each marker that repeats.
    private static string Repeated(string text, List<int> begins, List<int> ends)
    {
        var parts = new List<string>();
        foreach (var (name, positions) in new[] { ("begin", begins), ("end", ends) })
        {
            if (positions.Count > 1)
            {
                var lines = positions.Select(position => (text.AsSpan(0, position).Count('\n') + 1).ToString(System.Globalization.CultureInfo.InvariantCulture));
                parts.Add($"{name} marker on lines {string.Join(", ", lines)}");
            }
        }

        return string.Join("; ", parts);
    }

    private static string Splice(string existing, (int Begin, int End) span, string block) =>
        string.Concat(existing.AsSpan(0, span.Begin), block, existing.AsSpan(span.End + End.Length));

    // The start of every line (the first one after a byte order mark) that begins with prefix and passes followedBy.
    private static List<int> LinesStartingWith(string text, string prefix, Func<string, int, bool> followedBy)
    {
        var found = new List<int>();
        for (var index = text.IndexOf(prefix, StringComparison.Ordinal); index >= 0; index = text.IndexOf(prefix, index + 1, StringComparison.Ordinal))
        {
            if ((index == 0 || text[index - 1] == '\n' || (index == 1 && text[0] == ByteOrderMark)) && followedBy(text, index + prefix.Length))
            {
                found.Add(index);
            }
        }

        return found;
    }
}
