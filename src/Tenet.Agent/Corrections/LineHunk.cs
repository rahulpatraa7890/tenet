namespace Tenet.Agent.Corrections;

/// <summary>
/// One differing hunk of a line diff: <paramref name="OldLines"/> at 0-based line <paramref name="OldStart"/> of the old
/// text were replaced by <paramref name="NewLines"/> at line <paramref name="NewStart"/> of the new text. Either side may
/// be empty (a pure insertion or deletion), never both.
/// </summary>
internal sealed record LineHunk(int OldStart, IReadOnlyList<string> OldLines, int NewStart, IReadOnlyList<string> NewLines);
