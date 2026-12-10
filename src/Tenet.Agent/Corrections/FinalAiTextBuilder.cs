using Tenet.Core.Domain;

namespace Tenet.Agent.Corrections;

/// <summary>
/// Builds the AI's final text of each edited region in a session (SPEC.md §7.2 step 1 and "Region"; DECISIONS P2-2):
/// later edits replace earlier ones. Line endings are normalised to LF first (DECISIONS P2-7), so an edit's replaced
/// text is found in a region whatever line endings either was written with.
/// </summary>
internal sealed class FinalAiTextBuilder
{
    /// <summary>
    /// Returns the edited regions of one session's AI edits, ordered by their first edit. The edits are taken in
    /// transcript order (line offset, then seq), whatever order they are given in.
    /// </summary>
    public IReadOnlyList<EditedRegion> Build(IEnumerable<RegionEdit> sessionEdits)
    {
        var regions = new List<OpenRegion>();
        var position = 0;
        foreach (var edit in sessionEdits.OrderBy(e => e.AiEdit.LineOffset).ThenBy(e => e.AiEdit.Seq))
        {
            Apply(regions, edit, position++);
        }

        return [.. regions.Select(r => new EditedRegion(r.File, r.Text, [.. r.Chain]))];
    }

    private static void Apply(List<OpenRegion> regions, RegionEdit edit, int position)
    {
        var file = edit.AiEdit.File;
        var written = LineEndings.ToLf(edit.AiEdit.AfterText);
        if (edit.ReplacedText is null)
        {
            regions.RemoveAll(r => string.Equals(r.File, file, StringComparison.Ordinal));
            regions.Add(new OpenRegion(file, written, edit.AiEdit, position));
            return;
        }

        var replaced = LineEndings.ToLf(edit.ReplacedText);
        var target = FindRegion(regions, file, replaced);
        if (target is null)
        {
            regions.Add(new OpenRegion(file, written, edit.AiEdit, position));
        }
        else
        {
            target.Replace(replaced, written, edit.ReplaceAll, edit.AiEdit, position);
        }
    }

    // Empty replaced text occurs in every text, so it would join an arbitrary region; it starts its own. When several
    // regions hold the replaced text, the one changed last is the likeliest to still be in the file.
    private static OpenRegion? FindRegion(List<OpenRegion> regions, string file, string replaced) =>
        replaced.Length == 0
            ? null
            : regions
                .Where(r => string.Equals(r.File, file, StringComparison.Ordinal)
                    && r.Text.Contains(replaced, StringComparison.Ordinal))
                .MaxBy(r => r.LastChange);

    private sealed class OpenRegion(string file, string text, AiEdit firstEdit, int position)
    {
        private readonly List<AiEdit> chain = [firstEdit];

        public string File { get; } = file;

        public string Text { get; private set; } = text;

        public int LastChange { get; private set; } = position;

        public IReadOnlyList<AiEdit> Chain => chain;

        // A replace_all edit replaces every occurrence; any other edit only the first (DECISIONS P2-2a (4), P2-2c).
        public void Replace(string replaced, string written, bool replaceAll, AiEdit aiEdit, int changePosition)
        {
            if (replaceAll)
            {
                Text = Text.Replace(replaced, written, StringComparison.Ordinal);
            }
            else
            {
                var index = Text.IndexOf(replaced, StringComparison.Ordinal);
                Text = string.Concat(Text.AsSpan(0, index), written, Text.AsSpan(index + replaced.Length));
            }

            chain.Add(aiEdit);
            LastChange = changePosition;
        }
    }
}
