using Tenet.Core.Git;

namespace Tenet.Core.Tests.Git;

// FR-19, R-SEC-10, R-TEST-11: a repository whose own git config would run code during git calls (SPEC.md §7.13).
// Each route runs a script that leaves a marker file outside the repository:
//   core.fsmonitor; diff.external; a textconv driver chosen by .gitattributes; clean filters chosen by .gitattributes
//   and by .git/info/attributes; a process filter chosen by core.attributesFile; gpg.program with log.showSignature
//   on a signed commit.
// GitClient must never let one run. The "fixture is live" tests prove that the same repository does run each script
// for plain git, so the hostile tests cannot pass by accident on any OS.
[Trait("Category", "Integration")]
public sealed class HostileRepositoryTests : IAsyncLifetime
{
    private const string FsMonitor = "fsmonitor";
    private const string ExternalDiff = "external-diff";
    private const string Textconv = "textconv";
    private const string CleanFilter = "clean-filter";
    private const string InfoAttributesFilter = "info-attributes-filter";
    private const string AttributesFileFilter = "attributes-file-filter";
    private const string SignatureProgram = "signature-program";

    private TempGitRepository repository = null!;
    private MarkerScripts scripts = null!;
    private GitClient client = null!;
    private string head = null!;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public static TheoryData<string> Operations => ["log", "show", "diff", "staged diff", "hooks location", "index entries", "history", "commit changes"];

    // Plain git commands and the markers each one leaves in the hostile repository. Whether git stops at the failing
    // process filter or goes on to diff the files depends on its version and on timing, so the working-tree diff turns
    // external diff and textconv off; both are shown on the index, where no working-tree filter runs.
    public static TheoryData<string[], string[]> UnsafeCommands => new()
    {
        { ["diff", "--no-ext-diff", "--no-textconv", "HEAD"], [FsMonitor, CleanFilter, InfoAttributesFilter, AttributesFileFilter] },
        { ["diff", "--cached"], [ExternalDiff, FsMonitor] },
        { ["diff", "--no-ext-diff", "--cached"], [FsMonitor, Textconv] },
        { ["log", "-p"], [Textconv, SignatureProgram] },
        { ["show", "HEAD~1"], [Textconv] },
        { ["show", "HEAD"], [SignatureProgram] },
    };

    public async ValueTask InitializeAsync()
    {
        repository = await TempGitRepository.CreateAsync();
        scripts = new MarkerScripts(repository.Outside);
        repository.Write(".gitattributes", "*.txt diff=tenet-evil filter=tenet-evil\n");
        repository.Write("a.txt", "one\n");
        repository.Write("b.dat", "b\n");
        repository.Write("c.dat", "c\n");
        await repository.CommitAllAsync("first");
        repository.Write("a.txt", "one\ntwo\n");
        await repository.CommitAllAsync("second");
        head = await CommitWithSignatureHeaderAsync();
        repository.Write("a.txt", "one\ntwo\nstaged\n");
        await repository.GitAsync("add", "a.txt");
        repository.Write("a.txt", "one\ntwo\nstaged\nunstaged\n");
        repository.Write("b.dat", "b\nchanged\n");
        repository.Write("c.dat", "c\nchanged\n");

        // Configured last, so the set-up commands above run none of the scripts.
        File.WriteAllText(Path.Combine(repository.Root, ".git", "info", "attributes"), "b.dat filter=tenet-info\n");
        var attributesFile = Path.Combine(repository.Outside, "attributes");
        File.WriteAllText(attributesFile, "c.dat filter=tenet-global\n");
        await repository.GitAsync("config", "core.attributesFile", attributesFile.Replace('\\', '/'));
        await repository.GitAsync("config", "core.fsmonitor", scripts.Create(FsMonitor));
        await repository.GitAsync("config", "diff.external", scripts.Create(ExternalDiff));
        await repository.GitAsync("config", "diff.tenet-evil.textconv", scripts.Create(Textconv));
        await repository.GitAsync("config", "filter.tenet-evil.clean", scripts.Create(CleanFilter));
        await repository.GitAsync("config", "filter.tenet-info.clean", scripts.Create(InfoAttributesFilter));
        await repository.GitAsync("config", "filter.tenet-global.process", scripts.Create(AttributesFileFilter));
        await repository.GitAsync("config", "log.showSignature", "true");
        await repository.GitAsync("config", "gpg.program", scripts.Create(SignatureProgram));
        client = repository.Client();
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
        Assert.Empty(scripts.Written());

        await repository.TryGitAsync(null, command);

        Assert.Equal(expectedMarkers.Order(StringComparer.Ordinal), scripts.Written());
    }

    [Theory]
    [MemberData(nameof(Operations))]
    public async Task FR19_HostileRepository_GitClientRunsNoneOfItsScripts(string operation)
    {
        Assert.Empty(scripts.Written());

        var succeeded = operation switch
        {
            "log" => (await client.LogAsync("HEAD", 10, Token)).IsSuccess,
            "show" => (await client.ShowFileAsync(head, "a.txt", 1 << 24, Token)).IsSuccess,
            "diff" => (await client.DiffAsync(1 << 24, Token)).IsSuccess,
            "staged diff" => (await client.StagedDiffAsync(1 << 24, Token)).IsSuccess,
            "hooks location" => (await client.HooksLocationAsync(Token)).IsSuccess,
            "index entries" => (await repository.Index().EntriesAsync(["a.txt"], Token)) is { IsSuccess: true, Value: [{ Path: "a.txt", IsGitlink: false }] },
            "history" => (await client.FirstParentHistoryAsync(0, 10, 1 << 24, Token)) is { IsSuccess: true, Value.Commits.Count: 3 },
            "commit changes" => await CommitChangesOfEveryCommitAsync(),
            _ => throw new ArgumentOutOfRangeException(nameof(operation)),
        };

        Assert.True(succeeded, $"{operation} failed on the hostile repository.");
        Assert.Empty(scripts.Written());
    }

    // The results are git's real content, not the scripts' output.
    [Fact]
    public async Task FR19_HostileRepository_ResultsComeFromTheRealContent()
    {
        var diff = await client.DiffAsync(1 << 24, Token);
        var staged = await client.StagedDiffAsync(1 << 24, Token);
        var show = await client.ShowFileAsync(head, "a.txt", 1 << 24, Token);

        Assert.Equal([new DiffHunk("a.txt", 3, 2), new DiffHunk("b.dat", 2, 1), new DiffHunk("c.dat", 2, 1)], diff.Value);
        Assert.Equal([new DiffHunk("a.txt", 3, 1)], staged.Value);
        Assert.Equal("one\ntwo\n", show.Value);
        Assert.Empty(scripts.Written());
    }

    // The backtest's per-commit diff of the textconv'd file, for every commit of the history (DECISIONS P3-6 (f)).
    private async Task<bool> CommitChangesOfEveryCommitAsync()
    {
        var history = await client.FirstParentHistoryAsync(0, 10, 1 << 24, Token);
        foreach (var commit in history.Value.Commits)
        {
            if (!(await client.CommitChangesAsync(commit.Sha, commit.FirstParent, ["a.txt", "b.dat", "c.dat"], 1 << 24, Token)).IsSuccess)
            {
                return false;
            }
        }

        return history.IsSuccess;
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
        var output = await repository.GitOutputAsync(
            System.Text.Encoding.UTF8.GetBytes(commit), "hash-object", "-t", "commit", "-w", "--stdin");
        var sha = output.StandardOutput.Trim();
        await repository.GitAsync("update-ref", "HEAD", sha);
        return sha;
    }
}
