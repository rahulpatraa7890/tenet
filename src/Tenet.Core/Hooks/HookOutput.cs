namespace Tenet.Core.Hooks;

/// <summary>What the <c>tenet hook</c> process gives back to the tool that called it.</summary>
/// <param name="ExitCode">The process exit code.</param>
/// <param name="StandardOutput">Text for stdout (hook responses only, R-ERR-4).</param>
/// <param name="StandardError">Text for stderr.</param>
public sealed record HookOutput(int ExitCode, string StandardOutput, string StandardError);
