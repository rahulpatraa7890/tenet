namespace Tenet.Core.Processes;

/// <summary>What a finished process returned: its exit code and everything it wrote to stdout and stderr.</summary>
public sealed record ProcessOutput(int ExitCode, string StandardOutput, string StandardError);
