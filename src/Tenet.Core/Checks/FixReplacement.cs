namespace Tenet.Core.Checks;

/// <summary>
/// One concrete replacement of a rule's fix in a piece of code (SPEC.md §7.19; DECISIONS W4-f T4.15-4): the UTF-8 bytes
/// <c>[Start, End)</c> of the code become <c>Text</c>. Repository-derived code, never shown without redaction and escaping.
/// </summary>
public sealed record FixReplacement(int Start, int End, string Text);
