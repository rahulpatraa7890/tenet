using Tenet.Cli.Tests.Init;
using Tenet.Core.Repository;
using Tenet.Core.Results;
using Tenet.Tests.Shared;

namespace Tenet.Cli.Tests.Uninstall;

// FR-20 with a hostile repository on Windows (SPEC.md §5.7, §7.15; R-SEC-9, R-TEST-11): git can write a file committed
// as TENET~1/<name> into .tenet/<name> through the 8.3 short name of .tenet without listing .tenet/<name>. Uninstall asks
// the same CommittedFileGuard as the hooks, so such a record is refused and such a database or log is kept; a short name
// that cannot be read fails closed. Short names are faked so the tests run on every volume; the last one uses Windows.
[Trait("Category", "Integration")]
public sealed class UninstallShortNameTests : IAsyncLifetime
{
    private const string RecordPath = ".tenet/installed.yml";
    private const string EveryFlag =
        "version: 1\nclaude_settings_file: true\nclaude_folder: true\ngit_pre_commit: true\ngit_post_commit: true\n"
        + "husky_pre_commit: true\nhusky_post_commit: true\n";

    private TempRepository repository = null!;

    public async ValueTask InitializeAsync() => repository = await TempRepository.CreateAsync();

    public ValueTask DisposeAsync()
    {
        repository.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task FR20_PurgeWithADatabaseCommittedThroughTheShortNameOfDotTenet_KeepsItAndDeletesTheRest()
    {
        repository.Write(".tenet/tenet.db", "planted");
        repository.Write(".tenet/tenet.db-wal", "local");
        repository.Write(".tenet/logs/tenet-1.log", "line\n");
        await PlantAsync("TENET~1/tenet.db");

        var run = await UninstallRun.RunAsync(repository, purge: true, TenetShortName());

        Assert.Equal(1, run.ExitCode);
        Assert.Contains("TENET~1/tenet.db is tracked by git", run.Error, StringComparison.Ordinal);
        Assert.Contains("git rm --cached -- TENET~1/tenet.db", run.Error, StringComparison.Ordinal);
        Assert.Equal("planted", repository.Read(".tenet/tenet.db"));
        Assert.False(repository.Exists(".tenet/tenet.db-wal"));
        Assert.False(repository.Exists(".tenet/logs/tenet-1.log"));
    }

    [Fact]
    public async Task FR20_PurgeWithALogCommittedThroughTheShortNameOfDotTenet_KeepsIt()
    {
        repository.Write(".tenet/logs/tenet-1.log", "planted\n");
        await PlantAsync("TENET~1/logs/tenet-1.log");

        var run = await UninstallRun.RunAsync(repository, purge: true, TenetShortName());

        Assert.Equal(1, run.ExitCode);
        Assert.Contains("TENET~1/logs/tenet-1.log is tracked by git", run.Error, StringComparison.Ordinal);
        Assert.Equal("planted\n", repository.Read(".tenet/logs/tenet-1.log"));
    }

    [Fact]
    public async Task FR20_RecordCommittedThroughTheShortNameOfDotTenet_IsRefusedAndNoFileIsDeleted()
    {
        repository.Write(RecordPath, EveryFlag);
        await PlantAsync("TENET~1/installed.yml");
        repository.Write(".git/hooks/pre-commit", "#!/bin/sh\n");

        var run = await UninstallRun.RunAsync(repository, shortNames: TenetShortName());

        Assert.Equal(1, run.ExitCode);
        Assert.Contains("TENET~1/installed.yml is tracked by git", run.Error, StringComparison.Ordinal);
        Assert.Equal("#!/bin/sh\n", repository.Read(".git/hooks/pre-commit"));
    }

    [Fact]
    public async Task FR20_GitlinkAtTheShortNameOfDotTenet_TheRecordIsRefusedAndPurgeDeletesNothing()
    {
        repository.Write("seed.txt", "x\n");
        await repository.GitAsync("add", "seed.txt");
        await repository.GitAsync("commit", "--quiet", "-m", "seed");
        var head = (await repository.GitAsync("rev-parse", "HEAD")).Trim();
        await repository.GitAsync("update-index", "--add", "--cacheinfo", $"160000,{head},TENET~1");
        repository.Write(RecordPath, EveryFlag);
        repository.Write(".tenet/tenet.db", "db");
        repository.Write(".git/hooks/pre-commit", "#!/bin/sh\n");

        var run = await UninstallRun.RunAsync(repository, purge: true, TenetShortName());

        Assert.Equal(1, run.ExitCode);
        Assert.Contains(".tenet is a git submodule or nested repository", run.Error, StringComparison.Ordinal);
        Assert.Equal("#!/bin/sh\n", repository.Read(".git/hooks/pre-commit"));
        Assert.Equal("db", repository.Read(".tenet/tenet.db"));
    }

    // SPEC.md §5.7 (owner decisions 2026-11-26, 2026-11-27): a short name that cannot be read is not "no short name".
    [Theory]
    [InlineData(".tenet")]
    [InlineData(".tenet/installed.yml")]
    public async Task FR20_ShortNameOfTheRecordThatCannotBeRead_TheRecordIsRefused(string unreadable)
    {
        repository.Write(RecordPath, EveryFlag);
        repository.Write(".git/hooks/pre-commit", "#!/bin/sh\n");

        var run = await UninstallRun.RunAsync(repository, shortNames: new FailingShortNames(repository.PathOf(unreadable)));

        Assert.Equal(1, run.ExitCode);
        Assert.Contains("no short name for", run.Error, StringComparison.Ordinal);
        Assert.Equal("#!/bin/sh\n", repository.Read(".git/hooks/pre-commit"));
    }

    [Theory]
    [InlineData(".tenet")]
    [InlineData(".tenet/logs")]
    [InlineData(".tenet/tenet.db")]
    [InlineData(".tenet/logs/tenet-1.log")]
    public async Task FR20_PurgeWhenAShortNameCannotBeRead_DeletesNothing(string unreadable)
    {
        repository.Write(".tenet/tenet.db", "db");
        repository.Write(".tenet/logs/tenet-1.log", "line\n");

        var run = await UninstallRun.RunAsync(repository, purge: true, new FailingShortNames(repository.PathOf(unreadable)));

        Assert.Equal(1, run.ExitCode);
        Assert.Contains("no short name for", run.Error, StringComparison.Ordinal);
        Assert.Equal("db", repository.Read(".tenet/tenet.db"));
        Assert.Equal("line\n", repository.Read(".tenet/logs/tenet-1.log"));
    }

    // The attack itself with Windows' own short names: a database committed under the real short name of .tenet is kept.
    // Skipped where the test volume gives no 8.3 short names.
    [Fact]
    public async Task FR20_PurgeWithADatabaseCommittedUnderTheRealShortNameOfDotTenet_KeepsIt()
    {
        Assert.SkipUnless(ShortNameProbe.VolumeGivesShortNames(repository.Outside), "This volume gives no 8.3 short names (or this is not Windows).");
        repository.Write(".tenet/tenet.db", "planted");
        var shortName = ShortNameProbe.ShortNameOf(repository.PathOf(".tenet"));
        Assert.NotNull(shortName);
        await PlantAsync($"{shortName}/tenet.db");

        var run = await UninstallRun.RunAsync(repository, purge: true);

        Assert.Equal(1, run.ExitCode);
        Assert.Contains($"{shortName}/tenet.db is tracked by git", run.Error, StringComparison.Ordinal);
        Assert.Equal("planted", repository.Read(".tenet/tenet.db"));
    }

    // Puts a planted blob into the index under the given path, as a hostile commit would.
    private async Task PlantAsync(string indexPath)
    {
        repository.Write("planted.bin", "planted");
        var blob = (await repository.GitAsync("hash-object", "-w", repository.PathOf("planted.bin"))).Trim();
        File.Delete(repository.PathOf("planted.bin"));
        await repository.GitAsync("update-index", "--add", "--cacheinfo", $"100644,{blob},{indexPath}");
    }

    private FakeShortNames TenetShortName() => new(new() { [Path.GetFullPath(repository.PathOf(".tenet"))] = "TENET~1" });

    /// <summary>Short names from a fixed table of full paths; none for any other path.</summary>
    private sealed class FakeShortNames(Dictionary<string, string> names) : IShortNames
    {
        public Result<string?> Of(string fullPath) => Result<string?>.Success(names.GetValueOrDefault(Path.GetFullPath(fullPath)));
    }

    /// <summary>A short-name lookup that fails for one path, as Windows can for an existing file; none elsewhere.</summary>
    private sealed class FailingShortNames(string failingPath) : IShortNames
    {
        public Result<string?> Of(string fullPath) =>
            string.Equals(Path.GetFullPath(fullPath), Path.GetFullPath(failingPath), StringComparison.OrdinalIgnoreCase)
                ? Result<string?>.Failure(new Error(ErrorCode.FileWriteFailed, $"no short name for {fullPath}"))
                : Result<string?>.Success(null);
    }
}
