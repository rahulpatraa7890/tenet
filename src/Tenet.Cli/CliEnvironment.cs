using Tenet.Checks.AstGrep;
using Tenet.Core.Capture;
using Tenet.Core.Config;
using Tenet.Core.Processes;

namespace Tenet.Cli;

/// <summary>
/// What the CLI verbs take from the process: output streams, the working folder, the user config folders and the Claude
/// Code folder. The program fills it from the real process; tests pass their own, so no test touches the real home
/// folder (R-TEST-4).
/// </summary>
/// <param name="Output">Command output (stdout).</param>
/// <param name="Error">Warnings and errors for the user (stderr, R-ERR-4).</param>
/// <param name="WorkingDirectory">The folder the verb runs in.</param>
/// <param name="ConfigFolders">Where the user config lives (SPEC.md §5.1).</param>
/// <param name="ClaudeHome">The Claude Code data folder, under whose projects folder <c>tenet sync</c> reopens transcripts.</param>
internal sealed record CliEnvironment(TextWriter Output, TextWriter Error, string WorkingDirectory, ConfigFolders ConfigFolders, IClaudeHome ClaudeHome)
{
    /// <summary>
    /// The ast-grep binary and config the verbs run: those beside the running executable (DECISIONS P3-3 d); tests set the
    /// pinned copies.
    /// </summary>
    public AstGrepPaths AstGrep { get; init; } = BundledAstGrep.Beside(AppContext.BaseDirectory);

    /// <summary>The developer's answers to <c>tenet review</c> and <c>tenet learn --rule</c> (stdin); empty unless set, so the end of input is quit.</summary>
    public TextReader Input { get; init; } = TextReader.Null;

    /// <summary>
    /// True when standard input and standard output are both terminals, so <c>tenet init</c> may ask a question (SPEC.md
    /// §7.18 step 4) and <c>tenet learn --rule</c> can ask for its confirmation (§7.17 step 1); false unless set, so a
    /// test is never taken for a terminal.
    /// </summary>
    public bool IsTerminal { get; init; }

    /// <summary>
    /// The environment variables the verbs read, such as <c>EDITOR</c> (SPEC.md §7.7); tests pass their own, so no test
    /// starts the developer's real editor (R-TEST-4).
    /// </summary>
    public IEnvironmentVariables Variables { get; init; } = new ProcessEnvironmentVariables();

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
                Environment.GetEnvironmentVariable("HOME")),
            new ClaudeHome(
                Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR"),
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)))
        {
            Input = Console.In,
            IsTerminal = !Console.IsInputRedirected && !Console.IsOutputRedirected,
        };
}
