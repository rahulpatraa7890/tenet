namespace Tenet.Core.Tests.Git;

// SPEC.md §7.13 (owner decision 2026-11-26): every git call sets core.attributesFile=/dev/null, so an attributes file
// named by the repository's config is never read. Here it marks every file binary (-diff), which would hide the
// changed lines from Tenet; filters are blanked by name anyway, so this is the effect only /dev/null prevents.
[Trait("Category", "Integration")]
public sealed class HostileAttributesFileTests : IAsyncLifetime
{
    private TempGitRepository repository = null!;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => repository = await TempGitRepository.CreateAsync();

    public ValueTask DisposeAsync()
    {
        repository.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task FR19_AttributesFileNamedByTheRepository_IsNotRead()
    {
        repository.Write("a.txt", "one\ntwo\n");
        await repository.CommitAllAsync("first");
        repository.Write("a.txt", "one\ntwo\nthree\n");
        var attributesFile = Path.Combine(repository.Outside, "attributes");
        File.WriteAllText(attributesFile, "* -diff\n");
        await repository.GitAsync("config", "core.attributesFile", attributesFile.Replace('\\', '/'));

        // The fixture is live: plain git now treats the file as binary.
        Assert.Contains("Binary files", await repository.GitAsync("diff", "HEAD"), StringComparison.Ordinal);

        var diff = await repository.Client().DiffAsync(1 << 24, Token);

        Assert.True(diff.IsSuccess, diff.IsSuccess ? null : diff.Error.Message);
        var hunk = Assert.Single(diff.Value);
        Assert.Equal(("a.txt", 3, 1), (hunk.File, hunk.StartLine, hunk.LineCount));
    }
}
