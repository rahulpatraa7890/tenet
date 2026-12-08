using Tenet.Core.Doctor;

namespace Tenet.Cli.Doctor;

/// <summary>One check of <c>tenet doctor</c> and what it found.</summary>
internal sealed record DoctorCheck(string Name, DiagnosticResult Result);

/// <summary>
/// <c>tenet doctor</c> (SPEC.md §7.14; FR-20): runs every <see cref="IDiagnostic"/> in order and collects the results.
/// The checks only read, so doctor writes nothing and opens no network connection (R-SEC-14).
/// </summary>
internal sealed class DoctorService(IReadOnlyList<IDiagnostic> diagnostics)
{
    /// <summary>Runs every check, in order.</summary>
    public async Task<IReadOnlyList<DoctorCheck>> RunAsync(CancellationToken cancellationToken)
    {
        var checks = new List<DoctorCheck>(diagnostics.Count);
        foreach (var diagnostic in diagnostics)
        {
            checks.Add(new DoctorCheck(diagnostic.Name, await diagnostic.RunAsync(cancellationToken).ConfigureAwait(false)));
        }

        return checks;
    }
}
