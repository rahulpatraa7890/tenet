using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Tenet.Cli.Init;
using Tenet.Hooks.ClaudeCode;
using Tenet.Hooks.Git;

namespace Tenet.Cli.Tests.Init;

// R-SEC-15: the only commands init writes are the fixed `tenet hook <tool> <event>` forms, each with a timeout; and
// each one is an event this build handles, so no written hook ends in an "unknown event" warning on every call.
[Trait("Category", "Integration")]
public sealed partial class HookCommandTests : IAsyncLifetime
{
    private TempRepository repository = null!;

    public async ValueTask InitializeAsync() => repository = await TempRepository.CreateAsync();

    public ValueTask DisposeAsync()
    {
        repository.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task FR16_RSec15_EveryCommandInitWrites_IsAFixedTenetHookCommand()
    {
        await InitRun.RunAsync(repository);

        using var settings = JsonDocument.Parse(repository.Read(".claude/settings.json"));
        var commands = settings.RootElement.GetProperty("hooks").EnumerateObject()
            .SelectMany(hookEvent => hookEvent.Value.EnumerateArray())
            .SelectMany(group => group.GetProperty("hooks").EnumerateArray())
            .Select(handler =>
            {
                Assert.Equal(2, handler.GetProperty("timeout").GetInt32());
                return handler.GetProperty("command").GetString()!;
            })
            .ToList();
        var scriptLines = new[] { "pre-commit", "post-commit" }
            .SelectMany(hook => repository.Read(Path.Combine(".git", "hooks", hook)).Split('\n'))
            .Where(line => line.Length > 0 && !line.StartsWith("#!", StringComparison.Ordinal))
            .ToList();

        Assert.Equal(4, commands.Count);
        Assert.All(commands, command => Assert.Matches(FixedCommand(), command));
        Assert.Equal(2, scriptLines.Count);
        Assert.All(scriptLines, line => Assert.Matches(FixedCommand(), line[..^" # tenet".Length]));
        Assert.All(scriptLines, line => Assert.EndsWith(" # tenet", line, StringComparison.Ordinal));
    }

    [Fact]
    public async Task FR16_EveryClaudeCodeEventInitWrites_IsHandledByThisBuild()
    {
        var adapter = new ClaudeCodeHookAdapter();
        var payload = Encoding.UTF8.GetBytes(
            "{\"session_id\":\"5f2c3c84-9a43-4e43-a9d4-0b4b8f1c2d3e\",\"transcript_path\":\"" + JsonEncodedText.Encode(repository.PathOf("t.jsonl"))
            + "\",\"cwd\":\"" + JsonEncodedText.Encode(repository.Root) + "\",\"hook_event_name\":\"x\"}");

        foreach (var entry in ClaudeCodeHookEntry.All)
        {
            using var stream = new MemoryStream(payload);
            var request = await adapter.ReadRequestAsync(entry.HookEvent, stream, repository.Root, TestContext.Current.CancellationToken);
            Assert.True(request.IsSuccess, $"{entry.Command}: {(request.IsSuccess ? "" : request.Error.Message)}");
        }
    }

    [Theory]
    [InlineData("pre-commit")]
    [InlineData("post-commit")]
    public async Task FR16_EveryGitHookInitWrites_IsHandledByThisBuild(string hook)
    {
        using var empty = new MemoryStream();

        var request = await new GitHookAdapter().ReadRequestAsync(hook, empty, repository.Root, TestContext.Current.CancellationToken);

        Assert.True(request.IsSuccess);
    }

    [GeneratedRegex("^tenet hook (claude-code|git) [a-z]+(-[a-z]+)*$")]
    private static partial Regex FixedCommand();
}
