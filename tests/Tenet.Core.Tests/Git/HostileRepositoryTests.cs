using Tenet.Core.Git;
using Tenet.Core.Processes;

namespace Tenet.Core.Tests.Git;

// FR-19, R-SEC-10, R-TEST-11: a repository whose own git config would run code during git calls. Each hook point
// (core.fsmonitor, diff.external, a textconv driver and a clean filter chosen by .gitattributes, and gpg.program
// with log.showSignature on a signed commit) runs a script that leaves a marker file outside the repository.
// GitClient must never let one run. The "fixture is live" tests prove that the same repository does run each script
// for plain git, so the hostile tests cannot pass by accident on any OS.
[Trait("Category", "Integration")]
public sealed class HostileRepositoryTests : IAsyncLifetime
{
    private const string FsMonitor = "fsmonitor";
    private const string ExternalDiff = "external-diff";
    private const string Textconv = "textconv";
    private const string CleanFilter = "clean-filter";
    private const string SignatureProgram = "signature-program";

    private TempGitRepository repository = null!;
    private GitClient client = null!;
    private string head = null!;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public static TheoryData<string> Operations => ["log", "show", "diff", "staged diff"];

    // Plain git commands and the markers each one leaves in the hostile repository.
    public static TheoryData<string[], string[]> UnsafeCommands => new()
    {
        { ["diff", "HEAD"], [FsMonitor, ExternalDiff, CleanFilter] },
        { ["diff", "--cached"], [ExternalDiff, FsMonitor] },
        { ["diff", "--no-ext-diff", "HEAD"], [FsMonitor, Textconv, CleanFilter] },
        { ["log", "-p"], [Textconv, SignatureProgram] },
        { ["show", "HEAD~1"], [Textconv] },
        { ["show", "HEAD"], [SignatureProgram] },
    };

    public async ValueTask InitializeAsync()
    {
        repository = await TempGitRepository.CreateAsync();
        repository.Write(".gitattributes", "*.txt diff=tenet-evil filter=tenet-evil\n");
        repository.Write("a.txt", "one\n");
        await repository.CommitAllAsync("first");
        repository.Write("a.txt", "one\ntwo\n");
        await repository.CommitAllAsync("second");
        head = await CommitWithSignatureHeaderAsync();
        repository.Write("a.txt", "one\ntwo\nstaged\n");
        await repository.GitAsync("add", "a.txt");
        repository.Write("a.txt", "one\ntwo\nstaged\nunstaged\n");

        // Configured last, so the set-up commands above run none of the scripts.
        await repository.GitAsync("config", "core.fsmonitor", MarkerScript(FsMonitor));
        await repository.GitAsync("config", "diff.external", MarkerScript(ExternalDiff));
        await repository.GitAsync("config", "diff.tenet-evil.textconv", MarkerScript(Textconv));
        await repository.GitAsync("config", "filter.tenet-evil.clean", MarkerScript(CleanFilter));
        await repository.GitAsync("config", "log.showSignature", "true");
        await repository.GitAsync("config", "gpg.program", MarkerScript(SignatureProgram));
        client =new GitClient(new TimeoutProcessRunner(new SystemProcessRunner(), TimeSpan.FromSeconds(60)), repository.Root);
    }

    public ValueTask DisposeAsync()
    {
        repository.Dispose();
        return ValueTask.CompletedTask;
    }

    [Theory]
    [MemberData(nameof(UnsafeCommands))]
    public async Task FR19_HostileFixtureIsLive_PlainGitRunsTheMarkerScripts(string[] command, string[] expectedMarkers)
    {
        Assert.Empty(Markers());

        await repository.GitAsync(command);

        Assert.Equal(expectedMarkers.Order(StringComparer.Ordinal), Markers());
    }

    [Theory]
    [MemberData(nameof(Operations))]
    public async Task FR19_HostileRepository_GitClientRunsNoneOfItsScripts(string operation)
    {
        Assert.Empty(Markers());

        var succeeded = operation switch
        {
            "log" => (await client.LogAsync("HEAD", 10, Token)).IsSuccess,
            "show" => (await client.ShowFileAsync(head, "a.txt", Token)).IsSuccess,
            "diff" => (await client.DiffAsync(Token)).IsSuccess,
            "staged diff" => (await client.StagedDiffAsync(Token)).IsSuccess,
            _ => throw new ArgumentOutOfRangeException(nameof(operation)),
        };

        Assert.True(succeeded, $"{operation} failed on the hostile repository.");
        Assert.Empty(Markers());
    }

    // The results are git's real content, not the scripts' output.
    [Fact]
    public async Task FR19_HostileRepository_ResultsComeFromTheRealContent()
    {
        var diff = await client.DiffAsync(Token);
        var staged = await client.StagedDiffAsync(Token);
        var show = await client.ShowFileAsync(head, "a.txt", Token);

        Assert.Equal([new DiffHunk("a.txt", 3, 2)], diff.Value);
        Assert.Equal([new DiffHunk("a.txt", 3, 1)], staged.Value);
        Assert.Equal("one\ntwo\n", show.Value);
        Assert.Empty(Markers());
    }

    // A commit on top of HEAD with the same tree and a gpgsig header: enough for git to call gpg.program to verify it.
    private async Task<string> CommitWithSignatureHeaderAsync()
    {
        var tree = (await repository.GitAsync("rev-parse", "HEAD^{tree}")).Trim();
        var parent = (await repository.GitAsync("rev-parse", "HEAD")).Trim();
        var commit =
            $"tree {tree}\nparent {parent}\n" +
            "author Tenet Test <tenet-test@example.invalid> 1700000000 +0000\n" +
            "committer Tenet Test <tenet-test@example.invalid> 1700000000 +0000\n" +
            "gpgsig -----BEGIN PGP SIGNATURE-----\n \n iQ==\n -----END PGP SIGNATURE-----\n\nsigned\n";
        var sha = (await repository.GitWithInputAsync(commit, "hash-object", "-t", "commit", "-w", "--stdin")).Trim();
        await repository.GitAsync("update-ref", "HEAD", sha);
        return sha;
    }

    private string MarkerScript(string name)
    {
        var script = Path.Combine(repository.Outside, name + ".sh");
        var marker = Path.Combine(repository.Outside, "markers", name).Replace('\\', '/');
        Directory.CreateDirectory(Path.Combine(repository.Outside, "markers"));
        File.WriteAllText(script, $"#!/bin/sh\necho ran >> '{marker}'\n");
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        // git runs the script through its own sh, which takes forward slashes on Windows too.
        return script.Replace('\\', '/');
    }

    private string[] Markers() =>
        Directory.EnumerateFiles(Path.Combine(repository.Outside, "markers"))
            .Select(path => Path.GetFileName(path))
            .Order(StringComparer.Ordinal)
            .ToArray();
}
