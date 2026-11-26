namespace Tenet.Tests.Shared;

/// <summary>
/// Tests that measure the process's CPU time run alone, not alongside other tests of their assembly, so the CPU time
/// they read is spent by their own work only. Each test assembly compiles this definition in, so each has its own.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class CpuTimingCollection
{
    /// <summary>The collection name used by the tests that measure CPU time.</summary>
    public const string Name = "CPU timing";
}
