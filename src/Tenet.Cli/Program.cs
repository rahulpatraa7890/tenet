using Tenet.Cli;

// A hook call takes the slim graph, so it starts fast (R-PAT-11, R-PERF-1); every other verb takes the full one.
if (HookCompositionRoot.Handles(args))
{
    using var stdin = Console.OpenStandardInput();
    return await HookCompositionRoot.RunAsync(args, stdin, Console.Out, Console.Error, Environment.CurrentDirectory, CancellationToken.None);
}

return CompositionRoot.CreateRootCommand().Parse(args).Invoke();
