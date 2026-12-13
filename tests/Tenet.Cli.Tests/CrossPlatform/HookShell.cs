using System.Diagnostics;

namespace Tenet.Cli.Tests.CrossPlatform;

/// <summary>
/// A shell an AI tool or a developer runs Tenet's hook commands from (R-TEST-10; SPEC.md §3.2: on Windows Claude Code's
/// hook shell is Git Bash when installed, else PowerShell; on macOS and Linux a POSIX shell). A shell this machine does
/// not have skips the test with the reason; in CI (<c>CI=true</c>) a missing shell fails it, so a runner image that loses
/// one is noticed rather than skipped.
/// </summary>
internal sealed record HookShell(string Program, IReadOnlyList<string> CommandArguments)
{
    /// <summary>The shell names the tests run: bash, PowerShell 7 and Windows PowerShell.</summary>
    public const string Bash = "bash";

    /// <inheritdoc cref="Bash"/>
    public const string Pwsh = "pwsh";

    /// <inheritdoc cref="Bash"/>
    public const string WindowsPowerShell = "powershell";

    /// <summary>Every shell name, for a theory.</summary>
    public static TheoryData<string> All => [Bash, Pwsh, WindowsPowerShell];

    /// <summary>The shell named <paramref name="name"/>, or the test is skipped (failed in CI) when it is not here.</summary>
    public static HookShell Find(string name) => Shells[name]();

    private static readonly string[] PowerShellArguments = ["-NoProfile", "-NonInteractive", "-Command"];

    private static readonly Dictionary<string, Func<HookShell>> Shells = new(StringComparer.Ordinal)
    {
        [Bash] = () => new HookShell(BashProgram(), ["-c"]),
        [Pwsh] = () => new HookShell(
            Required(OnPath(OperatingSystem.IsWindows() ? "pwsh.exe" : "pwsh"), "PowerShell 7 (pwsh) is not installed."), PowerShellArguments),
        [WindowsPowerShell] = () => new HookShell(WindowsPowerShellProgram(), PowerShellArguments),
    };

    /// <summary>The start information that runs <paramref name="command"/>, a whole command line, in this shell.</summary>
    public ProcessStartInfo Start(string command, string workingDirectory)
    {
        var startInfo = new ProcessStartInfo(Program)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            WorkingDirectory = workingDirectory,
        };
        foreach (var argument in CommandArguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        startInfo.ArgumentList.Add(command);
        return startInfo;
    }

    // Git Bash on Windows: the bash.exe of Git for Windows, never the bash.exe of WSL that may come first on the PATH.
    private static string BashProgram()
    {
        if (!OperatingSystem.IsWindows())
        {
            return Required(OnPath("bash"), "bash is not installed.");
        }

        var startInfo = new ProcessStartInfo("git", "--exec-path") { UseShellExecute = false, RedirectStandardOutput = true };
        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("git did not start.");
        var execPath = process.StandardOutput.ReadToEnd().Trim();
        process.WaitForExit();
        var bash = Path.GetFullPath(Path.Combine(execPath, "..", "..", "..", "bin", "bash.exe"));
        return Required(File.Exists(bash) ? bash : null, "Git for Windows' bash.exe was not found next to git: " + bash);
    }

    private static string WindowsPowerShellProgram()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows PowerShell exists only on Windows; pwsh covers PowerShell on macOS and Linux.");
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe");
        return Required(File.Exists(path) ? path : null, "Windows PowerShell was not found: " + path);
    }

    private static string? OnPath(string program) =>
        (Environment.GetEnvironmentVariable("PATH") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(folder => Path.Combine(folder, program))
            .FirstOrDefault(File.Exists);

    private static string Required(string? path, string reason)
    {
        if (path is not null)
        {
            return path;
        }

        Assert.False(Environment.GetEnvironmentVariable("CI") == "true", reason + " CI must have it.");
        Assert.Skip(reason);
        return "";
    }
}
