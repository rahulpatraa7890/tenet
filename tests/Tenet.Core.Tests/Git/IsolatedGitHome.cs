using Tenet.Core.Tests.Git;

[assembly: AssemblyFixture(typeof(IsolatedGitHome))]

namespace Tenet.Core.Tests.Git;

/// <summary>
/// Points every git process the tests start at a throw-away home folder and global config, and turns the system config
/// off, so no test reads the developer's own git settings (R-TEST-4). Set once for the whole test assembly, before
/// any test runs, because child processes inherit this process's environment.
/// </summary>
public sealed class IsolatedGitHome : IDisposable
{
    private const string GlobalConfig =
        "[user]\n\tname = Tenet Test\n\temail = tenet-test@example.invalid\n" +
        "[init]\n\tdefaultBranch = main\n[core]\n\tautocrlf = false\n[commit]\n\tgpgsign = false\n";

    private static readonly Dictionary<string, string?> Originals = new(StringComparer.Ordinal);

    private readonly string folder;

    public IsolatedGitHome()
    {
        folder = Path.Combine(Path.GetTempPath(), "tenet-tests-git-home-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var config = Path.Combine(folder, "gitconfig");
        File.WriteAllText(config, GlobalConfig);
        Replace("HOME", folder);
        Replace("XDG_CONFIG_HOME", Path.Combine(folder, "xdg"));
        Replace("GIT_CONFIG_GLOBAL", config);
        Replace("GIT_CONFIG_NOSYSTEM", "1");
    }

    /// <summary>
    /// The variables this fixture replaced, with their values before it ran (null: not set). A child process that is
    /// not git, such as a <c>dotnet build</c>, gets them back: on Linux and macOS NuGet finds its package cache under HOME.
    /// </summary>
    public static IReadOnlyDictionary<string, string?> OriginalEnvironment => Originals;

    private static void Replace(string name, string value)
    {
        Originals.TryAdd(name, Environment.GetEnvironmentVariable(name));
        Environment.SetEnvironmentVariable(name, value);
    }

    public void Dispose() => Directory.Delete(folder, recursive: true);
}
