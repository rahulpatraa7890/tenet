namespace Tenet.Checks.RuleFiles;

/// <summary>
/// The rules for the text fields of a rule file (SPEC.md §5.3; DECISIONS P3-1 g). Text reaches AGENTS.md, the pre-edit
/// note and the model's failure message, so it is plain: a one-line field has no control character and no Unicode line
/// separator; a longer field may also hold line feeds and tabs. Lengths count UTF-16 code units. Each check returns the
/// problem, phrased to follow the field's name, or null.
/// </summary>
internal static class RuleTextRules
{
    public static Func<string, string?> OneLine(int max) => text =>
        text.Length == 0 || text.Length > max ? $"must be 1 to {max} characters."
        : text.Any(character => char.IsControl(character) || character is '\u2028' or '\u2029')
            ? "must be one line of plain text: no line break, tab or other control character."
            : null;

    public static Func<string, string?> LongText(int max) => text =>
        text.Length == 0 || text.Length > max ? $"must be 1 to {max} characters."
        : text.Any(character => char.IsControl(character) && character is not ('\n' or '\t'))
            ? "must be plain text: line feeds and tabs are allowed, other control characters are not."
            : null;
}
