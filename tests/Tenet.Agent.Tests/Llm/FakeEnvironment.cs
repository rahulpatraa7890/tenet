using Tenet.Core.Processes;

namespace Tenet.Agent.Tests.Llm;

/// <summary>Environment variables a test sets; never the real environment (R-TEST-4).</summary>
internal sealed class FakeEnvironment(Dictionary<string, string> values) : IEnvironmentVariables
{
    public string? Get(string name) => values.GetValueOrDefault(name);
}
