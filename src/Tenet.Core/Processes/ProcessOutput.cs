namespace Tenet.Core.Processes;

/// <summary>
/// What a finished process returned: its exit code and everything it wrote to stdout and stderr, decoded as UTF-8.
/// <see cref="StandardOutputBytes"/> holds stdout exactly as written, for output that must not be decoded and
/// re-encoded (a patch passed on to git patch-id).
/// </summary>
public sealed record ProcessOutput(int ExitCode, string StandardOutput, string StandardError)
{
    /// <summary>The raw bytes of stdout.</summary>
    public byte[] StandardOutputBytes { get; init; } = [];
}
