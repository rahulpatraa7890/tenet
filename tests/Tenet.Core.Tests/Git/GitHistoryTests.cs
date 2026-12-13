using Tenet.Core.Git;
using Tenet.Core.Results;

namespace Tenet.Core.Tests.Git;

// IGitHistory (SPEC.md §6, §7.6; DECISIONS P3-6 (c), (f)) against the real git on throw-away repositories (R-TEST-4):
// the backtest's first-parent history listing and one commit's -U0 changed line ranges.
[Trait("Category", "Integration")]
public sealed class GitHistoryTests : IAsyncLifetime
{
    private const int Limit = 1 << 24;

    private TempGitRepository repository = null!;
    private GitClient client = null!;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        repository = await TempGitRepository.CreateAsync();
        client = repository.Client();
    }

    public ValueTask DisposeAsync()
    {
        repository.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task FR08_History_IsFirstParentNewestFirst_WithEachCommitsParentAndChangedFiles()
    {
        repository.Write("a.ts", "one\n");
        var root = await repository.CommitAllAsync("root");
        repository.Write("b.ts", "b\n");
        repository.Write("dir/sp ace.ts", "c\n");
        var second = await repository.CommitAllAsync("second");
        var main = (await repository.GitAsync("rev-parse", "--abbrev-ref", "HEAD")).Trim();
        await repository.GitAsync("checkout", "--quiet", "-b", "side");
        repository.Write("side.ts", "s\n");
        var side = await repository.CommitAllAsync("side");
        await repository.GitAsync("checkout", "--quiet", main);
        repository.Write("a.ts", "one\ntwo\n");
        var third = await repository.CommitAllAsync("third");
        await repository.GitAsync("merge", "--quiet", "--no-ff", "-m", "merge", "side");
        var merge = (await repository.GitAsync("rev-parse", "HEAD")).Trim();

        var history = await client.FirstParentHistoryAsync(0, 10, Limit, Token);

        Assert.True(history.IsSuccess, history.IsSuccess ? null : history.Error.Message);
        Assert.Equal(
            [
                (merge, third, "side.ts"),
                (third, second, "a.ts"),
                (second, root, "b.ts|dir/sp ace.ts"),
                (root, (string?)null, "a.ts"),
            ],
            history.Value.Commits.Select(commit => (commit.Sha, commit.FirstParent, string.Join('|', commit.Files))));
        Assert.DoesNotContain(history.Value.Commits, commit => commit.Sha == side);
    }

    [Fact]
    public async Task FR08_History_IsReadInPages()
    {
        var shas = new List<string>();
        for (var i = 0; i < 5; i++)
        {
            repository.Write("a.ts", $"{i}\n");
            shas.Add(await repository.CommitAllAsync($"c{i}"));
        }

        var page = await client.FirstParentHistoryAsync(2, 2, Limit, Token);
        var last = await client.FirstParentHistoryAsync(4, 2, Limit, Token);
        var beyond = await client.FirstParentHistoryAsync(5, 2, Limit, Token);

        Assert.Equal([shas[2], shas[1]], page.Value.Commits.Select(commit => commit.Sha));
        Assert.Equal([shas[0]], last.Value.Commits.Select(commit => commit.Sha));
        Assert.Empty(beyond.Value.Commits);
        Assert.InRange(page.Value.OutputBytes, 2 * 82, 2 * 82 + 40);
    }

    [Fact]
    public async Task FR08_AnEmptyCommit_HasNoFiles()
    {
        repository.Write("a.ts", "one\n");
        await repository.CommitAllAsync("root");
        var empty = await repository.CommitAllAsync("empty");

        var history = await client.FirstParentHistoryAsync(0, 10, Limit, Token);

        Assert.Equal(empty, history.Value.Commits[0].Sha);
        Assert.Empty(history.Value.Commits[0].Files);
        Assert.Equal(["a.ts"], history.Value.Commits[1].Files);
    }

    // R-SEC-16: the listing has a limit; over it is ProcessOutputTooLarge, which the backtest records (DECISIONS P3-6 (c)).
    [Fact]
    public async Task RSec16_HistoryOverItsLimit_IsProcessOutputTooLarge()
    {
        repository.Write("a.ts", "one\n");
        await repository.CommitAllAsync("root");

        var history = await client.FirstParentHistoryAsync(0, 10, 10, Token);

        Assert.Equal(ErrorCode.ProcessOutputTooLarge, history.Error.Code);
    }

    [Fact]
    public async Task FR08_CommitChanges_GivesTheChangedRangesOfTheGivenFilesOnly()
    {
        repository.Write("a.ts", "1\n2\n3\n4\n5\n");
        repository.Write("other.ts", "x\n");
        var parent = await repository.CommitAllAsync("root");
        repository.Write("a.ts", "1\nTWO\n3\n5\nsix\n");
        repository.Write("other.ts", "y\n");
        repository.Write("new.ts", "n1\nn2\n");
        var commit = await repository.CommitAllAsync("change");

        var changes = await client.CommitChangesAsync(commit, parent, ["a.ts", "new.ts"], Limit, Token);

        Assert.True(changes.IsSuccess, changes.IsSuccess ? null : changes.Error.Message);
        Assert.Collection(
            changes.Value.OrderBy(file => file.Path, StringComparer.Ordinal),
            file =>
            {
                Assert.Equal(("a.ts", false), (file.Path, file.Deleted));
                Assert.Equal([new LineChange(2, 1, 2, 1), new LineChange(4, 1, 3, 0), new LineChange(5, 0, 5, 1)], file.Changes);
            },
            file =>
            {
                Assert.Equal(("new.ts", false), (file.Path, file.Deleted));
                Assert.Equal([new LineChange(0, 0, 1, 2)], file.Changes);
            });
    }

    [Fact]
    public async Task FR08_CommitChanges_OfARootCommit_AreAgainstTheEmptyTree()
    {
        repository.Write("a.ts", "1\n2\n");
        var root = await repository.CommitAllAsync("root");

        var changes = await client.CommitChangesAsync(root, null, ["a.ts"], Limit, Token);

        var file = Assert.Single(changes.Value);
        Assert.Equal([new LineChange(0, 0, 1, 2)], file.Changes);
    }

    [Fact]
    public async Task FR08_CommitChanges_MarkADeletedFile_AndARenameAsADeletionAndAnAddition()
    {
        repository.Write("gone.ts", "1\n2\n");
        repository.Write("old name.ts", "a\nb\nc\n");
        var parent = await repository.CommitAllAsync("root");
        File.Delete(Path.Combine(repository.Root, "gone.ts"));
        await repository.GitAsync("mv", "old name.ts", "new name.ts");
        var commit = await repository.CommitAllAsync("delete and rename");

        var changes = await client.CommitChangesAsync(commit, parent, ["gone.ts", "old name.ts", "new name.ts"], Limit, Token);

        Assert.Equal(
            [
                ("gone.ts", true, "1,2,0,0"),
                ("new name.ts", false, "0,0,1,3"),
                ("old name.ts", true, "1,3,0,0"),
            ],
            changes.Value
                .OrderBy(file => file.Path, StringComparer.Ordinal)
                .Select(file => (file.Path, file.Deleted, string.Join(';', file.Changes.Select(c => $"{c.OldStart},{c.OldCount},{c.NewStart},{c.NewCount}")))));
    }

    // A path that looks like an option or a pathspec is a literal path.
    [Fact]
    public async Task FR19_CommitChanges_TakesPathsLiterally()
    {
        repository.Write("[ab].ts", "1\n");
        repository.Write("a.ts", "1\n");
        var parent = await repository.CommitAllAsync("root");
        repository.Write("[ab].ts", "2\n");
        repository.Write("a.ts", "2\n");
        var commit = await repository.CommitAllAsync("change");

        var changes = await client.CommitChangesAsync(commit, parent, ["[ab].ts"], Limit, Token);

        Assert.Equal(["[ab].ts"], changes.Value.Select(file => file.Path));
    }

    // A repository's diff.interHunkContext must not merge -U0 hunks: a merged hunk would mark unchanged lines as changed.
    [Fact]
    public async Task FR08_CommitChanges_KeepHunksApart_WhateverTheRepositorysInterHunkContext()
    {
        await repository.GitAsync("config", "diff.interHunkContext", "5");
        repository.Write("a.ts", "1\n2\n3\n4\n5\n");
        var parent = await repository.CommitAllAsync("root");
        repository.Write("a.ts", "ONE\n2\n3\n4\nFIVE\n");
        var commit = await repository.CommitAllAsync("change");

        var changes = await client.CommitChangesAsync(commit, parent, ["a.ts"], Limit, Token);

        Assert.Equal([new LineChange(1, 1, 1, 1), new LineChange(5, 1, 5, 1)], Assert.Single(changes.Value).Changes);
    }

    // A file name that starts with `-` is a path, never an option, in the history listing and the diff.
    [Fact]
    public async Task FR19_AFileNameStartingWithADash_IsReadAsAPath()
    {
        repository.Write("-a.ts", "1\n");
        var parent = await repository.CommitAllAsync("root");
        repository.Write("-a.ts", "2\n");
        var commit = await repository.CommitAllAsync("change");

        var history = await client.FirstParentHistoryAsync(0, 10, Limit, Token);
        var changes = await client.CommitChangesAsync(commit, parent, ["-a.ts"], Limit, Token);

        Assert.Equal(["-a.ts"], history.Value.Commits[0].Files);
        var file = Assert.Single(changes.Value);
        Assert.Equal("-a.ts", file.Path);
        Assert.Equal([new LineChange(1, 1, 1, 1)], file.Changes);
    }

    [Fact]
    public async Task RSec16_CommitChangesOverTheLimit_IsProcessOutputTooLarge()
    {
        repository.Write("a.ts", "1\n");
        var parent = await repository.CommitAllAsync("root");
        repository.Write("a.ts", string.Concat(Enumerable.Repeat("line\n", 100)));
        var commit = await repository.CommitAllAsync("change");

        var changes = await client.CommitChangesAsync(commit, parent, ["a.ts"], 100, Token);

        Assert.Equal(ErrorCode.ProcessOutputTooLarge, changes.Error.Code);
    }

    // Windows limits a command line to 32,767 characters: many paths are asked for in several git calls.
    [Fact]
    public async Task FR08_CommitChanges_ForMorePathsThanOneCommandLineHolds_AreStillAllRead()
    {
        repository.Write("a.ts", "1\n");
        var parent = await repository.CommitAllAsync("root");
        repository.Write("a.ts", "2\n");
        var commit = await repository.CommitAllAsync("change");
        var paths = Enumerable.Range(0, 2000).Select(i => $"missing/{new string('x', 80)}/{i}.ts").Append("a.ts").ToArray();

        var changes = await client.CommitChangesAsync(commit, parent, paths, Limit, Token);

        Assert.True(changes.IsSuccess, changes.IsSuccess ? null : changes.Error.Message);
        Assert.Equal(["a.ts"], changes.Value.Select(file => file.Path));
    }

    [Fact]
    public async Task FR08_CommitChanges_WithNoPaths_AsksGitNothing()
    {
        var changes = await client.CommitChangesAsync(new string('a', 40), null, [], Limit, Token);

        Assert.True(changes.IsSuccess);
        Assert.Empty(changes.Value);
    }
}
