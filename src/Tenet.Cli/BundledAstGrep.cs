using Tenet.Checks.AstGrep;
using Tenet.Core.Results;

namespace Tenet.Cli;

/// <summary>
/// The ast-grep that ships beside <c>tenet</c> (SPEC.md §7.13; DECISIONS P3-3 d): the pinned binary of the RID that was
/// built and Tenet's fixed <c>sgconfig.yml</c>, copied into the build output and the publish folder by Tenet.Cli.csproj.
/// Both come from Tenet's install folder, never from a repository.
/// </summary>
internal static class BundledAstGrep
{
    /// <summary>The binary and config in <paramref name="folder"/>, the folder of the running executable.</summary>
    public static AstGrepPaths Beside(string folder) =>
        new(Path.Combine(folder, OperatingSystem.IsWindows() ? "ast-grep.exe" : "ast-grep"), Path.Combine(folder, "sgconfig.yml"));

    /// <summary>
    /// The message for an engine failure: when the binary or config is missing, which one and what to do; otherwise the
    /// engine's own message.
    /// </summary>
    public static string Explain(Error error, AstGrepPaths paths)
    {
        ArgumentNullException.ThrowIfNull(error);
        ArgumentNullException.ThrowIfNull(paths);
        var missing = !File.Exists(paths.Binary) ? paths.Binary : !File.Exists(paths.Config) ? paths.Config : null;
        return missing is null
            ? error.Message
            : $"the bundled ast-grep file {missing} was not found; it ships beside tenet, so reinstall Tenet.";
    }
}
