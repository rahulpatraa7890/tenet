namespace Tenet.Core.Hooks;

/// <summary>What a hook call has to report, in Tenet's own terms; the tool's adapter turns it into exit code and output.</summary>
public sealed record HookResponse
{
    private HookResponse(string? violationMessage, bool hasBlockModeViolation, string? denyReason)
    {
        ViolationMessage = violationMessage;
        HasBlockModeViolation = hasBlockModeViolation;
        DenyReason = denyReason;
    }

    /// <summary>Nothing to report.</summary>
    public static HookResponse Nothing { get; } = new(null, false, null);

    /// <summary>The rendered failure message (SPEC.md §4.3), or null when there is nothing to report.</summary>
    public string? ViolationMessage { get; }

    /// <summary>True when at least one reported violation is of a <c>block</c>-mode rule (SPEC.md §4.1).</summary>
    public bool HasBlockModeViolation { get; }

    /// <summary>
    /// Why the tool call about to run is denied (SPEC.md §7.16), shown to the model; null when it is not denied. Only an
    /// event that runs before a tool call can deny it; at any other event the adapter writes nothing for it.
    /// </summary>
    public string? DenyReason { get; }

    /// <summary>Warn or block violations, with their rendered failure <paramref name="message"/>.</summary>
    public static HookResponse Violations(string message, bool hasBlockModeViolation)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(message);
        return new HookResponse(message, hasBlockModeViolation, null);
    }

    /// <summary>Deny the tool call about to run, telling the model <paramref name="reason"/>.</summary>
    public static HookResponse Deny(string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        return new HookResponse(null, false, reason);
    }
}
