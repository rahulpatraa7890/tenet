namespace Tenet.Core.Doctor;

/// <summary>
/// One <c>tenet doctor</c> check (SPEC.md §7.14; Strategy, R-PAT-1): its name and its result, with a fix hint when
/// something is wrong. A check only reads: it writes nothing and opens no network connection (R-SEC-14).
/// </summary>
public interface IDiagnostic
{
    /// <summary>The short, fixed name shown at the start of the check's line, for example <c>git</c>.</summary>
    string Name { get; }

    /// <summary>Runs the check.</summary>
    Task<DiagnosticResult> RunAsync(CancellationToken cancellationToken);
}
