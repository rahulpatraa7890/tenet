using System.Diagnostics;
using System.Text.Json;
using Tenet.Cli.Tests.Init;

namespace Tenet.Cli.Tests.Doctor;

/// <summary>
/// DECISIONS G4-b, SPEC.md §7.13: a <c>git</c> program committed at the repository root, the current folder of hooks and
/// verbs, is never run in place of the real git (R-SEC-9). The real <c>tenet</c> built next to the tests runs in its own
/// process with the repository as its current folder, since that is the folder the operating system would search.
/// </summary>
public sealed class PlantedGitProgramTests
{
    private static readonly TimeSpan ProcessTimeout = TimeSpan.FromSeconds(60);

    [Fact]
    public async Task FR19_AGitProgramAtTheRepositoryRoot_IsNotRun_AndTheRealGitIs()
    {
        using var repository = await TempRepository.CreateAsync();
        Directory.CreateDirectory(repository.ConfigHome);
        var marker = Path.Combine(repository.Outside, "planted-git-ran");
        Plant(repository.Root, marker);

        var (exitCode, output, error) = await RunTenetAsync(repository, "doctor", "--format", "json");

        Assert.False(File.Exists(marker), "The git program planted in the repository was run.");
        var git = GitCheck(output, exitCode, error);
        Assert.True(git.Status == "ok", $"git check: {git.Status}: {git.Message}");
        Assert.Contains("is installed", git.Message, StringComparison.Ordinal);
    }

    // On Unix a shell script that writes the marker. On Windows CreateProcess would start only `git.exe` from the current
    // folder (it never adds .cmd or .bat), so the plant is a copy of a system program that is not git: if it ran, git's
    // version could not be read and the git check would fail.
    private static void Plant(string root, string marker)
    {
        if (OperatingSystem.IsWindows())
        {
            File.Copy(Path.Combine(Environment.SystemDirectory, "hostname.exe"), Path.Combine(root, "git.exe"));
            return;
        }

        var script = Path.Combine(root, "git");
        File.WriteAllText(script, $"#!/bin/sh\necho ran > '{marker}'\necho 'git version 9.9.9'\n");
        File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    private static (string Status, string Message) GitCheck(string output, int exitCode, string error)
    {
        using var report = JsonDocument.Parse(output);
        foreach (var check in report.RootElement.GetProperty("checks").EnumerateArray())
        {
            if (check.GetProperty("name").GetString() == "git")
            {
                return (check.GetProperty("status").GetString()!, check.GetProperty("message").GetString()!);
            }
        }

        Assert.Fail($"No git check in the doctor report (exit {exitCode}): {output} {error}");
        return default;
    }

    private static async Task<(int ExitCode, string Output, string Error)> RunTenetAsync(TempRepository repository, params string[] args)
    {
        var startInfo = new ProcessStartInfo(TenetExecutable())
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            WorkingDirectory = repository.Root,
        };
        foreach (var arg in args)
        {
            startInfo.ArgumentList.Add(arg);
        }

        // R-TEST-4: the user config folders are fake ones beside the repository, never the real ones.
        foreach (var variable in new[] { "APPDATA", "XDG_CONFIG_HOME", "HOME", "USERPROFILE" })
        {
            startInfo.Environment[variable] = repository.ConfigHome;
        }

        // Windows' default search: this variable, when the test runner happens to set it, stops CreateProcess looking in
        // the current folder, which would hide what this test is about.
        startInfo.Environment.Remove("NoDefaultCurrentDirectoryInExePath");

        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("tenet did not start.");
        process.StandardInput.Close();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(ProcessTimeout);
        var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
        var error = process.StandardError.ReadToEndAsync(timeout.Token);
        await process.WaitForExitAsync(timeout.Token);
        return (process.ExitCode, await output, await error);
    }

    private static string TenetExecutable()
    {
        var name = OperatingSystem.IsWindows() ? "tenet.exe" : "tenet";
        var path = Path.Combine(AppContext.BaseDirectory, name);
        Assert.True(File.Exists(path), $"{name} not found next to the tests in {AppContext.BaseDirectory}.");
        return path;
    }
}
