using Tenet.Core.Doctor;

namespace Tenet.Cli.Doctor;

/// <summary>doctor runs inside a git repository (SPEC.md §7.14); <paramref name="repositoryRoot"/> is null when it does not.</summary>
internal sealed class RepositoryDiagnostic(string? repositoryRoot) : IDiagnostic
{
    /// <inheritdoc />
    public string Name => "repository";

    /// <inheritdoc />
    public Task<DiagnosticResult> RunAsync(CancellationToken cancellationToken) =>
        Task.FromResult(repositoryRoot is null
            ? DiagnosticResult.Fail("This folder is not inside a git repository.", "Run `tenet doctor` in your project's folder.")
            : DiagnosticResult.Ok($"Inside the git repository {repositoryRoot}."));
}
