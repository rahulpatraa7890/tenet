using Tenet.Core.Storage;

namespace Tenet.Agent.Corrections;

/// <summary>
/// The <c>after</c> of a chat correction (SPEC.md §7.3; DECISIONS P2-30 (c)): the region's whole text after the first
/// later AI edit to it, with the region model of §7.2. The region starts as the written text of the corrected edit
/// (LF-normalised); a later <c>Edit</c> of the same file whose replaced text occurs in it changes it (every occurrence
/// when <c>replace_all</c> is true, else the first); a later <c>Write</c> of the same file replaces it.
/// </summary>
internal static class ChatCorrectionAfter
{
    /// <summary>The region's text after the first later edit to it, or null when no later edit touches it.</summary>
    public static string? Find(string file, string regionText, IEnumerable<SessionAiEdit> laterEdits)
    {
        foreach (var edit in laterEdits)
        {
            if (!string.Equals(edit.AiEdit.File, file, StringComparison.Ordinal))
            {
                continue;
            }

            var written = LineEndings.ToLf(edit.AiEdit.AfterText);
            if (edit.ReplacedText is null)
            {
                return written;
            }

            // An empty replaced text starts a new region (DECISIONS P2-2a (2)).
            var replaced = LineEndings.ToLf(edit.ReplacedText);
            var index = replaced.Length == 0 ? -1 : regionText.IndexOf(replaced, StringComparison.Ordinal);
            if (index < 0)
            {
                continue;
            }

            return edit.ReplaceAll
                ? regionText.Replace(replaced, written, StringComparison.Ordinal)
                : string.Concat(regionText.AsSpan(0, index), written, regionText.AsSpan(index + replaced.Length));
        }

        return null;
    }
}
