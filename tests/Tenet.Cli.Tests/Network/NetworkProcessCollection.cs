namespace Tenet.Cli.Tests.Network;

/// <summary>
/// The runtime half of the network test (SPEC.md §7.23; DECISIONS W4-f T4.14-1): programs run under
/// strace (<see cref="ConnectTrace"/>), which exists on Linux only, so these tests run on Linux only (documented in SPEC.md
/// §7.23); elsewhere they are skipped. They carry the <see cref="Category"/> trait and run alone in this collection, so the
/// hooks among them keep their real 2 s budget; CI runs the category in its own Linux step, after the AOT publish.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class NetworkProcessCollection
{
    /// <summary>The collection name.</summary>
    public const string Name = "Network process";

    /// <summary>The value of the <c>Category</c> trait CI filters on.</summary>
    public const string Category = "NetworkProcess";
}
