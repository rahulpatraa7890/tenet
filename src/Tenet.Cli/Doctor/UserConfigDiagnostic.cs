using Tenet.Core.Config;
using Tenet.Core.Doctor;
using Tenet.Core.Results;

namespace Tenet.Cli.Doctor;

/// <summary>
/// The user config loads (SPEC.md §5.1, §7.14). A missing one is a warning: Tenet works without it, with learning off.
/// Error messages never contain a value from the file (R-ERR-5).
/// </summary>
/// <param name="userConfigPath">The user config file, or why it cannot be found.</param>
/// <param name="open">The loader for a user config file.</param>
internal sealed class UserConfigDiagnostic(Result<string> userConfigPath, Func<string, IUserConfig> open) : IDiagnostic
{
    /// <inheritdoc />
    public string Name => "user-config";

    /// <inheritdoc />
    public Task<DiagnosticResult> RunAsync(CancellationToken cancellationToken)
    {
        if (!userConfigPath.IsSuccess)
        {
            return Task.FromResult(DiagnosticResult.Fail(
                userConfigPath.Error.Message, "Set APPDATA (Windows), or XDG_CONFIG_HOME or HOME (other systems)."));
        }

        var path = userConfigPath.Value;
        var loaded = open(path).Load();
        return Task.FromResult(
            loaded.IsSuccess ? DiagnosticResult.Ok($"{path} loads.")
            : loaded.Error.Code == ErrorCode.FileNotFound
                ? DiagnosticResult.Warn($"There is no user config at {path}, so learning is off.", "Run `tenet init` to create one with provider: none.")
                : DiagnosticResult.Fail(loaded.Error.Message, $"Correct {path} as the message says."));
    }
}
