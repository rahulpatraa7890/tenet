namespace Tenet.Core.Hooks;

/// <summary>What a hook call has to report, in Tenet's own terms; the tool's adapter turns it into exit code and output.</summary>
public sealed record HookResponse
{
    private HookResponse(string? violationMessage, bool hasBlockModeViolation, string? developerNotes)
    {
        ViolationMessage = violationMessage;
        HasBlockModeViolation = hasBlockModeViolation;
        DeveloperNotes = developerNotes;
    }

    /// <summary>Nothing to report.</summary>
    public static HookResponse Nothing { get; } = new(null, false, null);

    /// <summary>The rendered failure message (SPEC.md §4.3), or null when there is nothing to report.</summary>
    public string? ViolationMessage { get; }

    /// <summary>True when at least one reported violation is of a <c>block</c>-mode rule (SPEC.md §4.1).</summary>
    public bool HasBlockModeViolation { get; }

    /// <summary>
    /// Lines for the developer, printed after the message (notices, TENET_BYPASS lines), each ending with a line feed; null
    /// when there are none. Only an adapter whose output reaches the developer prints them (git); an AI tool's adapter never
    /// shows them to the model (SPEC.md §4.2; DECISIONS W4-f T4.6-4).
    /// </summary>
    public string? DeveloperNotes { get; }

    /// <summary>Warn or block violations, with their rendered failure <paramref name="message"/>.</summary>
    public static HookResponse Violations(string message, bool hasBlockModeViolation)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(message);
        return new HookResponse(message, hasBlockModeViolation, null);
    }

    /// <summary>This response with <paramref name="notes"/> for the developer; empty notes leave it as it is.</summary>
    public HookResponse WithDeveloperNotes(string notes)
    {
        ArgumentNullException.ThrowIfNull(notes);
        return notes.Length == 0 ? this : new HookResponse(ViolationMessage, HasBlockModeViolation, notes);
    }
}
