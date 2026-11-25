using Tenet.Cli.Init;
using Tenet.Core.Config;

namespace Tenet.Cli.Tests.Init;

/// <summary>Runs <c>tenet init</c> on a <see cref="TempRepository"/> through the real object graph, with a fake user config folder.</summary>
internal sealed record InitRun(int ExitCode, string Output, string Error)
{
    public static async Task<InitRun> RunAsync(TempRepository repository, bool noHooks = false)
    {
        var folders = new ConfigFolders(OperatingSystem.IsWindows(), repository.ConfigHome, repository.ConfigHome, repository.ConfigHome);
        var service = CompositionRoot.CreateInitService(repository.Root, folders, repository.EmptyAttributesFile);
        using var output = new StringWriter();
        using var error = new StringWriter();
        var exitCode = await new InitHandler(service, output, error).RunAsync(noHooks, TestContext.Current.CancellationToken);
        return new InitRun(exitCode, output.ToString(), error.ToString());
    }

    public override string ToString() => $"exit {ExitCode}\nstdout:\n{Output}\nstderr:\n{Error}";
}
