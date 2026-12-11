namespace Tenet.Cli.Tests;

/// <summary>
/// The native AOT <c>tenet</c> the HookProcess tests run (owner decision 2026-12-11, G1-e in docs/DECISIONS.md): a fast
/// start, like a real install, so the real 2 s hook budget of SPEC.md §3.3 measures Tenet and not the JIT's start-up.
/// The path comes only from the test environment, the <see cref="Variable"/> environment variable, which CI sets to the
/// executable it publishes in the same job. Unset, the test is skipped with how to produce one; set to a file that does
/// not exist, the test fails, so a wrong path never passes silently.
/// </summary>
internal static class HookProcessExecutable
{
    /// <summary>The environment variable holding the full path of the AOT-published <c>tenet</c> executable.</summary>
    public const string Variable = "TENET_HOOK_TEST_EXE";

    /// <summary>The AOT executable's full path; skips the test when <see cref="Variable"/> is not set.</summary>
    public static string FullPath()
    {
        var path = Environment.GetEnvironmentVariable(Variable);
        if (string.IsNullOrEmpty(path))
        {
            var name = OperatingSystem.IsWindows() ? "tenet.exe" : "tenet";
            Assert.Skip(
                $"No native AOT tenet to run: set {Variable} to its full path. Produce one with "
                + "`dotnet publish src/Tenet.Cli -c Release -r <rid> -p:PublishAot=true -o artifacts/publish/<rid>`, then set "
                + $"{Variable} to artifacts/publish/<rid>/{name} (full path).");
        }

        Assert.True(File.Exists(path), $"{Variable} is set to '{path}', but no such file exists.");
        return path;
    }
}
