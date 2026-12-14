using Tenet.Core.Git;
using Tenet.Core.Processes;
using Tenet.Core.Results;

namespace Tenet.Core.Tests.Git;

// GitIndex against the real git on throw-away repositories (R-TEST-4).
[Trait("Category", "Integration")]
public sealed class GitIndexTests : IAsyncLifetime
{
    private TempGitRepository repository = null!;
    private GitIndex index = null!;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        repository = await TempGitRepository.CreateAsync();
        index = repository.Index();
    }

    public ValueTask DisposeAsync()
    {
        repository.Dispose();
        return ValueTask.CompletedTask;
    }

    // SPEC.md §5.7, §6 IGitIndex (owner decisions 2026-11-26): a tenet.db that git tracks is refused, so tracking is read
    // from the index: staged and committed paths are listed, untracked ones are not.
    [Fact]
    public async Task IndexEntries_SeeStagedAndCommittedPaths_NotUntrackedOnes()
    {
        repository.Write(".tenet/tenet.db", "x");
        repository.Write(".tenet/tenet.db-wal", "x");
        var untracked = await EntriesAsync(".tenet/tenet.db-wal");

        await repository.GitAsync("add", "--", ".tenet/tenet.db-wal");
        var staged = await EntriesAsync(".tenet/tenet.db-wal", ".tenet/tenet.db");
        await repository.CommitAllAsync("plant");
        var committed = await EntriesAsync(".tenet/tenet.db", ".tenet/tenet.db-wal");

        Assert.Empty(untracked);
        Assert.Equal([new GitIndexEntry(".tenet/tenet.db-wal", false)], staged);
        Assert.Equal([new GitIndexEntry(".tenet/tenet.db", false), new GitIndexEntry(".tenet/tenet.db-wal", false)], committed);
    }

    // A path is literal: a glob or magic pathspec in it matches nothing else; letter case does not matter, and the entry
    // comes back spelled as git has it.
    [Fact]
    public async Task IndexEntries_MatchPathsLiterally_InAnyCase_AsGitSpellsThem()
    {
        repository.Write(".Tenet/TENET.db", "x");
        await repository.CommitAllAsync("plant");

        var glob = await EntriesAsync(".tenet/tenet.d*");
        var magic = await EntriesAsync(":(glob).tenet/*");
        var otherCase = await EntriesAsync(".tenet/tenet.db");

        Assert.Empty(glob);
        Assert.Empty(magic);
        Assert.Equal([new GitIndexEntry(".Tenet/TENET.db", false)], otherCase);
    }

    // SPEC.md §5.7 (T1.13 security review): git lists no file inside a submodule, so a gitlink (mode 160000) is marked.
    [Fact]
    public async Task IndexEntries_MarkASubmoduleEntry_AsAGitlink()
    {
        repository.Write(".tenet/config.yml", "version: 1\n");
        var head = await repository.CommitAllAsync("seed");
        await repository.GitAsync("update-index", "--add", "--cacheinfo", $"160000,{head},.tenet/rules/vendor");
        await repository.GitAsync("update-index", "--add", "--cacheinfo", $"160000,{head},TENET~1");

        var entries = await EntriesAsync(".tenet", "tenet~1");

        Assert.Equal(
            [new GitIndexEntry(".tenet/config.yml", false), new GitIndexEntry(".tenet/rules/vendor", true), new GitIndexEntry("TENET~1", true)],
            entries.OrderBy(entry => entry.Path, StringComparer.Ordinal));
    }

    // One hardened ls-files call answers every path of the question (SPEC.md §6: fewer git processes per hook).
    [Fact]
    public async Task IndexEntries_RunOneHardenedLsFilesWithStages_AndALiteralPathspecPerPath()
    {
        var real = new SystemProcessRunner();
        var recording = new RecordingProcessRunner(request => real.RunAsync(request, Token).GetAwaiter().GetResult());
        IGitIndex hardened = new GitIndex(recording, GitLocators.OnPath(), repository.Root);

        var result = await hardened.EntriesAsync([".tenet", "TENET~1/tenet.db"], Token);

        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.Message);
        Assert.Equal(2, recording.Requests.Count);
        Assert.All(recording.Requests, request => Assert.Contains("core.attributesFile=/dev/null", request.Arguments));
        Assert.Equal(
            ["ls-files", "-z", "--stage", "--", ":(literal,icase).tenet", ":(literal,icase)TENET~1/tenet.db"],
            recording.Requests[1].Arguments.SkipWhile(argument => argument != "ls-files"));
    }

    // A path with a tab or a line break, planted in the index as a hostile commit could, comes back whole (-z output).
    // Git for Windows refuses such a path by default (core.protectNTFS), so only the plant turns that off.
    [Fact]
    public async Task IndexEntries_ReadARealPathWithATabAndALineBreak_Whole()
    {
        var blob = (await repository.GitOutputAsync("x"u8.ToArray(), "hash-object", "-w", "--stdin")).StandardOutput.Trim();
        await repository.GitAsync("-c", "core.protectNTFS=false", "update-index", "--add", "--cacheinfo", $"100644,{blob},.tenet/a\tb");
        await repository.GitAsync("-c", "core.protectNTFS=false", "update-index", "--add", "--cacheinfo", $"100644,{blob},.tenet/c\nd");

        var entries = await EntriesAsync(".tenet");

        Assert.Equal(
            [new GitIndexEntry(".tenet/a\tb", false), new GitIndexEntry(".tenet/c\nd", false)],
            entries.OrderBy(entry => entry.Path, StringComparer.Ordinal));
    }

    // DECISIONS P3-6 (t): the backtest reads the index in pages, each with its own output limit.
    [Fact]
    public async Task IndexListing_HasTheGivenOutputLimit()
    {
        repository.Write("a.ts", "1\n");
        repository.Write("b.ts", "1\n");
        await repository.GitAsync("add", "--all");
        IGitIndexListing listing = index;

        var whole = await listing.ListAsync(["."], 1024, Token);
        var over = await listing.ListAsync(["."], 60, Token);

        Assert.Equal([new GitIndexEntry("a.ts", false), new GitIndexEntry("b.ts", false)], whole.Value);
        Assert.Equal(ErrorCode.ProcessOutputTooLarge, over.Error.Code);
    }

    private async Task<IReadOnlyList<GitIndexEntry>> EntriesAsync(params string[] paths)
    {
        var result = await index.EntriesAsync(paths, Token);
        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.Message);
        return result.Value;
    }
}
