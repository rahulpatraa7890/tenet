using System.Runtime.InteropServices;
using Tenet.Checks.AstGrep;
using Tenet.Cli.Doctor;
using Tenet.Cli.Tests.Init;
using Tenet.Core.Config;

namespace Tenet.Cli.Tests.Doctor;

/// <summary>
/// Runs <c>tenet doctor</c> through the real object graph in <paramref name="WorkingDirectory"/>, with the fake user
/// config folder of a <see cref="TempRepository"/> (R-TEST-4), and splits its text output into one line per check.
/// </summary>
internal sealed record DoctorRun(int ExitCode, string Output, string WorkingDirectory)
{
    public static Task<DoctorRun> RunAsync(TempRepository repository) => RunAsync(repository, repository.Root);

    /// <summary>The pinned ast-grep that the build fetched and checked, and Tenet's own config beside it.</summary>
    public static AstGrepPaths PinnedAstGrep
    {
        get
        {
            var tools = Path.Combine(RepositoryRoot.Find(), "tools", "ast-grep");
            return new AstGrepPaths(
                Path.Combine(tools, RuntimeInformation.RuntimeIdentifier, OperatingSystem.IsWindows() ? "ast-grep.exe" : "ast-grep"),
                Path.Combine(tools, "sgconfig.yml"));
        }
    }

    public static async Task<DoctorRun> RunAsync(
        TempRepository repository, string workingDirectory, DoctorFormat format = DoctorFormat.Text, AstGrepPaths? astGrep = null)
    {
        var folders = new ConfigFolders(OperatingSystem.IsWindows(), repository.ConfigHome, repository.ConfigHome, repository.ConfigHome);
        var diagnostics = CompositionRoot.CreateDiagnostics(workingDirectory, folders, astGrep);
        using var output = new StringWriter();
        var exitCode = await new DoctorHandler(new DoctorService(diagnostics), output).RunAsync(format, TestContext.Current.CancellationToken);
        return new DoctorRun(exitCode, output.ToString(), workingDirectory);
    }

    /// <summary>The check names in the order they were printed.</summary>
    public IReadOnlyList<string> Names => [.. Lines.Select(line => line.Name)];

    /// <summary>Each printed line as status word, check name and the rest.</summary>
    public IReadOnlyList<(string Status, string Name, string Text)> Lines =>
    [
        .. Output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line =>
        {
            var trimmed = line.TrimEnd('\r');
            var status = trimmed[..trimmed.IndexOf(' ', StringComparison.Ordinal)];
            var rest = trimmed[status.Length..].TrimStart();
            var colon = rest.IndexOf(": ", StringComparison.Ordinal);
            return (status, rest[..colon], rest[(colon + 2)..]);
        }),
    ];

    /// <summary>The status word and text of the check named <paramref name="name"/>.</summary>
    public (string Status, string Text) Check(string name)
    {
        var line = Lines.Where(line => line.Name == name).ToList();
        Assert.True(line.Count == 1, $"Expected one '{name}' line.\n{this}");
        return (line[0].Status, line[0].Text);
    }

    public override string ToString() => $"exit {ExitCode}\n{Output}";
}
