namespace Tenet.Cli.Tests.Capture;

/// <summary>
/// The tests that run the real <c>tenet hook</c> program run alone: other tests of this assembly loading the machine
/// would eat the hook's real 2 s budget (SPEC.md §3.3).
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class HookProcessCollection
{
    /// <summary>The collection name used by the tests that run <c>tenet hook</c> as a child process.</summary>
    public const string Name = "Hook process";
}
