using System.Diagnostics;
using Tenet.Cli;

// The hook budget counts from here (SPEC.md §3.3), so this stays the first statement of the program.
var started = Stopwatch.GetTimestamp();

// A hook call takes the slim graph, so it starts fast (R-PAT-11, R-PERF-1); every other verb takes the full one.
if (HookCompositionRoot.Handles(args))
{
    return HookCompositionRoot.Run(args, started, Console.OpenStandardInput, Console.Out, Console.Error, () => Environment.CurrentDirectory);
}

return CompositionRoot.Run(args, Console.Out, Console.Error, () => Environment.CurrentDirectory);
