namespace Tenet.Core.Doctor;

/// <summary>
/// The result of one <c>tenet doctor</c> check (SPEC.md §7.14): its status, one line saying what was found, and, for a
/// warning or a failure, a one-line fix hint.
/// </summary>
public sealed record DiagnosticResult
{
    private DiagnosticResult(DiagnosticStatus status, string message, string? fixHint)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(message);
        if (status != DiagnosticStatus.Ok)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(fixHint);
        }

        Status = status;
        Message = message;
        FixHint = fixHint;
    }

    /// <summary>ok, warn or fail.</summary>
    public DiagnosticStatus Status { get; }

    /// <summary>What the check found.</summary>
    public string Message { get; }

    /// <summary>What to do about it; null when the part works.</summary>
    public string? FixHint { get; }

    /// <summary>The part works.</summary>
    public static DiagnosticResult Ok(string message) => new(DiagnosticStatus.Ok, message, null);

    /// <summary>The part works but needs attention; <paramref name="fixHint"/> says what to do.</summary>
    public static DiagnosticResult Warn(string message, string fixHint) => new(DiagnosticStatus.Warn, message, fixHint);

    /// <summary>The part is broken; <paramref name="fixHint"/> says how to fix it.</summary>
    public static DiagnosticResult Fail(string message, string fixHint) => new(DiagnosticStatus.Fail, message, fixHint);

    /// <summary>
    /// One result for several findings of one check: the worst status, the messages of the findings with that problem
    /// or worse (all of them when everything is fine), and each different hint once.
    /// </summary>
    public static DiagnosticResult Combine(IReadOnlyList<DiagnosticResult> results)
    {
        ArgumentOutOfRangeException.ThrowIfZero(results.Count);
        var worst = results.Max(result => result.Status);
        var shown = worst == DiagnosticStatus.Ok ? results : [.. results.Where(result => result.Status != DiagnosticStatus.Ok)];
        var hints = shown.Select(result => result.FixHint).OfType<string>().Distinct(StringComparer.Ordinal).ToList();
        return new DiagnosticResult(
            worst,
            string.Join(' ', shown.Select(result => result.Message)),
            hints.Count == 0 ? null : string.Join(' ', hints));
    }
}
