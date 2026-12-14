namespace Tenet.Core.Tests.Git;

// IGitClient.UserNameAsync against the real git (SPEC.md §7.7; DECISIONS P3-9 (c)): the approver of a rule. The test
// assembly's isolated global config sets user.name "Tenet Test" (IsolatedGitHome).
[Trait("Category", "Integration")]
public sealed class GitUserNameTests : IAsyncLifetime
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
    public async Task FR09_UserName_IsTheGlobalName()
    {
        var name = await repository.Client().UserNameAsync(Token);

        Assert.True(name.IsSuccess, name.IsSuccess ? null : name.Error.Message);
        Assert.Equal("Tenet Test", name.Value);
    }

    [Fact]
    public async Task FR09_UserName_IsTheRepositorysOwnNameWhenSet()
    {
        await repository.GitAsync("config", "user.name", "Ann Example");

        var name = await repository.Client().UserNameAsync(Token);

        Assert.Equal("Ann Example", name.Value);
    }
}
