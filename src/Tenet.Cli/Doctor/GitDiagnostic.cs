using Tenet.Core.Doctor;
using Tenet.Core.Git;
using Tenet.Core.Results;

namespace Tenet.Cli.Doctor;

/// <summary>git is found and is 2.45 or later (SPEC.md §7.13, §7.14), asked through the hardened git client.</summary>
internal sealed class GitDiagnostic(IGitClient git) : IDiagnostic
{
    private static readonly string Install = $"Install git {GitVersion.Minimum} or later and make sure `git` is on your PATH.";

    /// <inheritdoc />
    public string Name => "git";

    /// <inheritdoc />
    public async Task<DiagnosticResult> RunAsync(CancellationToken cancellationToken)
    {
        var version = await git.VersionAsync(cancellationToken).ConfigureAwait(false);
        if (!version.IsSuccess)
        {
            return version.Error.Code == ErrorCode.ProcessStartFailed
                ? DiagnosticResult.Fail("git was not found.", Install)
                : DiagnosticResult.Fail(version.Error.Message, Install);
        }

        return version.Value < GitVersion.Minimum
            ? DiagnosticResult.Fail($"git {version.Value} is installed, but Tenet needs {GitVersion.Minimum} or later.", Install)
            : DiagnosticResult.Ok($"git {version.Value} is installed ({GitVersion.Minimum} or later is needed).");
    }
}
