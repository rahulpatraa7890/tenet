namespace Tenet.Core.Tests.Processes;

/// <summary>
/// The tests that clear the test host's own standard handle inheritance (DECISIONS P2-32 (a), (h)). The change stays for
/// the rest of the test run: a process the host starts afterwards no longer inherits its standard handles, which no
/// other test relies on. They run alone, in their own collection, so no test starting a process runs while it happens.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class HandleInheritanceCollection
{
    /// <summary>The collection name used by the tests that clear this process's handle inheritance.</summary>
    public const string Name = "Handle inheritance";
}
