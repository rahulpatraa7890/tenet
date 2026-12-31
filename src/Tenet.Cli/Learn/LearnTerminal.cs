using Tenet.Core.Processes;

namespace Tenet.Cli.Learn;

/// <summary>
/// What the confirmation dialogue of <c>tenet learn --rule</c> needs from the process (SPEC.md §7.17; DECISIONS P3-11,
/// P3-9): whether standard input and output are an interactive terminal, the developer's answers and the dialogue's
/// output, the environment variables (<c>EDITOR</c>) and the runner that gives the editor the terminal. Tests pass their
/// own, so no test starts a real editor (R-TEST-4).
/// </summary>
/// <param name="IsInteractive">True when the developer can answer at a terminal.</param>
/// <param name="Input">The developer's answers.</param>
/// <param name="Output">Where the dialogue is printed.</param>
/// <param name="Variables">The environment variables, for <c>EDITOR</c>.</param>
/// <param name="Editor">Runs <c>$EDITOR</c> with the terminal's streams.</param>
internal sealed record LearnTerminal(Func<bool> IsInteractive, TextReader Input, TextWriter Output, IEnvironmentVariables Variables, IInteractiveProcessRunner Editor);
