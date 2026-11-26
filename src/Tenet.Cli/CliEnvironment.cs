using Tenet.Core.Config;

namespace Tenet.Cli;

/// <summary>
/// What the CLI verbs take from the process: output streams, the working folder and the user config folders. The
/// program fills it from the real process; tests pass their own, so no test touches the real home folder (R-TEST-4).
/// </summary>
/// <param name="Output">Command output (stdout).</param>
/// <param name="Error">Warnings and errors for the user (stderr, R-ERR-4).</param>
/// <param name="WorkingDirectory">The folder the verb runs in.</param>
/// <param name="ConfigFolders">Where the user config lives (SPEC.md §5.1).</param>
internal sealed record CliEnvironment(TextWriter Output, TextWriter Error, string WorkingDirectory, ConfigFolders ConfigFolders)
{
    /// <summary>The environment of this process.</summary>
    public static CliEnvironment FromProcess() =>
        new(
            Console.Out,
            Console.Error,
            Environment.CurrentDirectory,
            new ConfigFolders(
                OperatingSystem.IsWindows(),
                Environment.GetEnvironmentVariable("APPDATA"),
                Environment.GetEnvironmentVariable("XDG_CONFIG_HOME"),
                Environment.GetEnvironmentVariable("HOME")));
}
