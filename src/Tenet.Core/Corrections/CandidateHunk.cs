namespace Tenet.Core.Corrections;

/// <summary>
/// One differing hunk between the AI's final text of an edited region and the committed text of that region: a candidate
/// silent correction that the noise filters may drop (SPEC.md §7.2 step 3). Lines are redacted, LF-normalised and carry no
/// line ending.
/// </summary>
/// <param name="File">The repo-relative path of the file.</param>
/// <param name="AiLines">The AI's lines of the hunk; empty when the developer only added lines.</param>
/// <param name="CommittedLines">The committed lines of the hunk; empty when the developer only deleted lines.</param>
/// <param name="OtherAiWrittenTexts">
/// The written texts of every AI edit (any session) made before the commit that is not part of this region's chain.
/// </param>
/// <param name="PatchAlreadyScanned">True when another commit with the same <c>patch_id</c> has <c>corrections_scanned_at</c> set.</param>
public sealed record CandidateHunk(
    string File,
    IReadOnlyList<string> AiLines,
    IReadOnlyList<string> CommittedLines,
    IReadOnlyList<string> OtherAiWrittenTexts,
    bool PatchAlreadyScanned);
