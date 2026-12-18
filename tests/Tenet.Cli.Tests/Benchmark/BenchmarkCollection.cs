namespace Tenet.Cli.Tests.Benchmark;

/// <summary>
/// The timing benchmarks of SPEC.md §7.23 (DECISIONS W4-f T4.12-2, T4.12-3). They carry the <see cref="Category"/> trait
/// and run in this collection with parallelization disabled, so nothing else in the assembly runs beside them. CI runs
/// the category only on <c>merge/queue</c> and <c>main</c>, in its own job on all three operating systems, and never
/// retries it. Like the HookProcess tests they run the native AOT build named by <see cref="HookProcessExecutable"/>,
/// and are skipped without it.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class BenchmarkCollection
{
    /// <summary>The collection name.</summary>
    public const string Name = "Benchmark";

    /// <summary>The value of the <c>Category</c> trait CI filters on.</summary>
    public const string Category = "Benchmark";
}
