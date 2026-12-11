namespace Tenet.Core.Processes;

/// <summary>
/// Reads the process's environment variables: LLM keys, proxy and certificate settings (SPEC.md §5.1). Injected, so
/// tests never read the real environment (R-TEST-4).
/// </summary>
public interface IEnvironmentVariables
{
    /// <summary>The value of <paramref name="name"/>, or null when it is not set.</summary>
    string? Get(string name);
}
