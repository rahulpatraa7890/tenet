using System.Globalization;

namespace Tenet.Core.Domain;

/// <summary>
/// Where a correction was found, built only from keys, so finding the same correction again gives the same
/// <see cref="Value"/> (ARCHITECTURE.md §5, <c>corrections.evidence_ref</c>). A chat correction is placed by the
/// <c>events</c> key of its user message; a silent one by its commit, the <c>ai_edits</c> key of the AI edit that
/// started the edited region (SPEC.md §7.2) and the 0-based index of the hunk in that region's diff. The session id
/// and commit sha are plain keys that the store checks by format (SPEC.md §6).
/// </summary>
public sealed record EvidenceRef
{
    private EvidenceRef(CorrectionSource source, string sessionId, string? commitSha, long lineOffset, int seq, int? hunk)
    {
        ArgumentNullException.ThrowIfNull(sessionId);
        ArgumentOutOfRangeException.ThrowIfNegative(lineOffset);
        ArgumentOutOfRangeException.ThrowIfNegative(seq);
        Source = source;
        SessionId = sessionId;
        CommitSha = commitSha;
        LineOffset = lineOffset;
        Seq = seq;
        Hunk = hunk;
    }

    /// <summary>The kind of correction this place belongs to.</summary>
    public CorrectionSource Source { get; }

    /// <summary>The session of the user message (chat) or of the corrected AI edits (silent).</summary>
    public string SessionId { get; }

    /// <summary>The commit of a silent correction; null for a chat correction.</summary>
    public string? CommitSha { get; }

    /// <summary>The transcript line of the user message (chat) or of the AI edit that started the region (silent).</summary>
    public long LineOffset { get; }

    /// <summary>The item within that transcript line.</summary>
    public int Seq { get; }

    /// <summary>The 0-based hunk of the region's diff (silent); null for a chat correction.</summary>
    public int? Hunk { get; }

    /// <summary>The stored text: <c>&lt;session&gt;:&lt;line_offset&gt;:&lt;seq&gt;</c> or <c>&lt;sha&gt;:&lt;session&gt;:&lt;line_offset&gt;:&lt;seq&gt;:&lt;hunk&gt;</c>.</summary>
    public string Value => CommitSha is null
        ? string.Create(CultureInfo.InvariantCulture, $"{SessionId}:{LineOffset}:{Seq}")
        : string.Create(CultureInfo.InvariantCulture, $"{CommitSha}:{SessionId}:{LineOffset}:{Seq}:{Hunk}");

    /// <summary>A chat correction found at the user message with this <c>events</c> key.</summary>
    public static EvidenceRef ForChat(string sessionId, long lineOffset, int seq) =>
        new(CorrectionSource.Chat, sessionId, null, lineOffset, seq, null);

    /// <summary>
    /// A silent correction: hunk <paramref name="hunk"/> of the region started by the AI edit with this <c>ai_edits</c>
    /// key, in commit <paramref name="commitSha"/>.
    /// </summary>
    public static EvidenceRef ForSilentGit(string commitSha, string sessionId, long lineOffset, int seq, int hunk)
    {
        ArgumentNullException.ThrowIfNull(commitSha);
        ArgumentOutOfRangeException.ThrowIfNegative(hunk);
        return new(CorrectionSource.SilentGit, sessionId, commitSha, lineOffset, seq, hunk);
    }
}
