using Tenet.Core.Config;
using Tenet.Core.Doctor;
using Tenet.Core.Results;

namespace Tenet.Cli.Doctor;

/// <summary>
/// The repo config <c>.tenet/config.yml</c> loads and has no forbidden key (SPEC.md §5.2, §7.14; FR-19). The loader
/// explains a forbidden key (an LLM setting, endpoint, key or command) and never repeats a value (R-ERR-5).
/// </summary>
internal sealed class RepoConfigDiagnostic(IRepoConfig repoConfig) : IDiagnostic
{
    /// <inheritdoc />
    public string Name => "repo-config";

    /// <inheritdoc />
    public Task<DiagnosticResult> RunAsync(CancellationToken cancellationToken)
    {
        var loaded = repoConfig.Load();
        return Task.FromResult(
            loaded.IsSuccess ? DiagnosticResult.Ok(".tenet/config.yml loads and has no forbidden key.")
            : loaded.Error.Code == ErrorCode.FileNotFound
                ? DiagnosticResult.Fail(".tenet/config.yml is missing.", "Run `tenet init`.")
                : DiagnosticResult.Fail(loaded.Error.Message, "Correct .tenet/config.yml as the message says."));
    }
}
