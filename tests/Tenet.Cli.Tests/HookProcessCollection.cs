namespace Tenet.Cli.Tests;

/// <summary>
/// The tests whose outcome depends on the real <c>tenet hook</c> program finishing within its real 2 s budget (SPEC.md
/// §3.3). They carry the <see cref="Category"/> trait and run in this collection, with parallelization disabled, so no
/// other test of the assembly runs beside them; CI runs the category in its own step, with nothing else in parallel
/// (owner decision 2026-12-10, G1-b in docs/DECISIONS.md). They run the native AOT build named by
/// <see cref="HookProcessExecutable"/> (owner decision 2026-12-11, G1-e); a plain <c>dotnet test</c> runs them when that is
/// set and skips them otherwise.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class HookProcessCollection
{
    /// <summary>The collection name.</summary>
    public const string Name = "Hook process";

    /// <summary>The value of the <c>Category</c> trait CI filters on.</summary>
    public const string Category = "HookProcess";
}
