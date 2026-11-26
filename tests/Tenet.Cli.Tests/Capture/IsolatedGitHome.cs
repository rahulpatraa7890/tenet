using Tenet.Cli.Tests.Capture;

[assembly: AssemblyFixture(typeof(IsolatedGitHome))]

namespace Tenet.Cli.Tests.Capture;

/// <summary>
/// Points every git process the tests start (and the hooks and verbs they run, in process or as tenet) at a throw-away
/// home folder and global config, with the system config off, so no test reads the developer's git settings (R-TEST-4).
/// </summary>
public sealed class IsolatedGitHome : IDisposable
{
    private const string GlobalConfig =
        "[user]\n\tname = Tenet Test\n\temail = tenet-test@example.invalid\n" +
        "[init]\n\tdefaultBranch = main\n[core]\n\tautocrlf = false\n[commit]\n\tgpgsign = false\n";

    private readonly string folder;

    public IsolatedGitHome()
    {
        folder = Path.Combine(Path.GetTempPath(), "tenet-tests-git-home-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var config = Path.Combine(folder, "gitconfig");
        File.WriteAllText(config, GlobalConfig);
        Environment.SetEnvironmentVariable("HOME", folder);
        Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", Path.Combine(folder, "xdg"));
        Environment.SetEnvironmentVariable("GIT_CONFIG_GLOBAL", config);
        Environment.SetEnvironmentVariable("GIT_CONFIG_NOSYSTEM", "1");
    }

    public void Dispose() => Directory.Delete(folder, recursive: true);
}
