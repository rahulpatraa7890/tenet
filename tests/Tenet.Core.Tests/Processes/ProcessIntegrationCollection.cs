namespace Tenet.Core.Tests.Processes;

/// <summary>Real-process tests run alone, not alongside other tests, so CPU load cannot stretch their timings.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ProcessIntegrationCollection
{
    /// <summary>The collection name used by the tests that start real processes.</summary>
    public const string Name = "Process integration";
}
