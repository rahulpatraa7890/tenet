using Tenet.Core.Doctor;

namespace Tenet.Cli.Doctor;

/// <summary>Runs a check once and keeps its result, so a later check can wait for it without running it again.</summary>
internal sealed class OnceDiagnostic(IDiagnostic inner) : IDiagnostic
{
    private Task<DiagnosticResult>? result;

    /// <inheritdoc />
    public string Name => inner.Name;

    /// <inheritdoc />
    public Task<DiagnosticResult> RunAsync(CancellationToken cancellationToken) => result ??= inner.RunAsync(cancellationToken);
}
