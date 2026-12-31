using Tenet.Checks.AstGrep;
using Tenet.Core.Processes;

namespace Tenet.Cli;

/// <summary>
/// The limits and git runner of one <c>tenet hook</c> call: the work's <paramref name="Budget"/> (at most
/// <paramref name="MaximumBudget"/>: 2 s for a real hook, longer only in tests), the <paramref name="WorkStop"/>, counted from
/// <paramref name="StartTimestamp"/>, at which that budget ends (SPEC.md §3.3: about 200 ms before the 2 s), the runner every git process goes
/// through, the locator that finds git in PATH once for the whole call (DECISIONS G4-b), the
/// <see cref="System.Diagnostics.Stopwatch"/> timestamp the budget counts from (SPEC.md §3.3), what starts a detached
/// <c>tenet learn</c> after Stop and post-commit (null: none is started, as in tests), the bundled ast-grep the checks run
/// (<paramref name="AstGrep"/>), and the environment pre-commit reads <c>TENET_BYPASS</c> and <c>CLAUDECODE</c> from.
/// </summary>
internal sealed record HookSettings(
    TimeSpan Budget,
    TimeSpan WorkStop,
    TimeSpan MaximumBudget,
    IProcessRunner GitRunner,
    IExecutableLocator Executables,
    long StartTimestamp,
    IDetachedTenetStarter? LearnStarter,
    AstGrepPaths AstGrep,
    IEnvironmentVariables Environment);
