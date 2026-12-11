using System.Globalization;

namespace Tenet.Agent.Corrections;

/// <summary>
/// The C1 pre-filter's message rules (SPEC.md §9.1 item 1; DECISIONS P2-30 (e)): plain code drops a user message that
/// cannot be a correction, so it costs no call. In doubt the message is kept. Whether the message follows an AI edit,
/// and whether that edit's file has a language, are decided by <see cref="ChatCorrectionDetector"/>.
/// </summary>
internal static class C1PreFilter
{
    /// <summary>Longer messages are pasted content.</summary>
    public const int MaxMessageLength = 4_000;

    private const string Interrupted = "[Request interrupted by user";

    private static readonly HashSet<string> Approvals = new(StringComparer.Ordinal)
    {
        "ok", "okay", "k", "yes", "yep", "yeah", "y", "sure", "thanks", "thank you", "thx", "ty", "continue", "go on",
        "go ahead", "proceed", "next", "lgtm", "looks good", "good", "great", "perfect", "nice", "cool", "done",
    };

    private static readonly string[] ToolMarkers =
    [
        "<command-name>", "<command-message>", "<local-command-stdout>", "<bash-input>", "<bash-stdout>", "<bash-stderr>",
    ];

    /// <summary>True when <paramref name="message"/> (stored, redacted text) cannot be a correction.</summary>
    public static bool Drops(string message)
    {
        ArgumentNullException.ThrowIfNull(message);

        var trimmed = message.Trim();
        return trimmed.Length == 0
            || message.Length > MaxMessageLength
            || IsApproval(trimmed)
            || IsCommandOrToolOutput(trimmed)
            || trimmed.StartsWith(Interrupted, StringComparison.Ordinal);
    }

    private static bool IsApproval(string trimmed)
    {
        var span = trimmed.AsSpan();
        var start = 0;
        var end = span.Length;
        while (start < end && IsTrimmed(span[start]))
        {
            start++;
        }

        while (end > start && IsTrimmed(span[end - 1]))
        {
            end--;
        }

        return Approvals.Contains(span[start..end].ToString().ToLowerInvariant());
    }

    private static bool IsTrimmed(char c) => char.IsWhiteSpace(c) || char.IsPunctuation(c);

    private static bool IsCommandOrToolOutput(string trimmed)
    {
        if (ToolMarkers.Any(marker => trimmed.StartsWith(marker, StringComparison.Ordinal)))
        {
            return true;
        }

        // A slash command's first word is "/" and a letter, with no second "/" (a path such as /usr/lib is kept).
        if (trimmed.Length < 2 || trimmed[0] != '/' || !char.IsLetter(trimmed[1]))
        {
            return false;
        }

        var wordEnd = trimmed.AsSpan().IndexOfAny(" \t\r\n");
        var word = wordEnd < 0 ? trimmed.AsSpan() : trimmed.AsSpan(0, wordEnd);
        return word[1..].IndexOf('/') < 0;
    }
}
