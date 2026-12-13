using System.Text;
using System.Text.Json;

namespace Tenet.Cli.Tests.Init;

// SPEC.md §7.11: Tenet's Claude Code hook entries are merged into the existing .claude/settings.json; existing entries
// are kept byte for byte (Tenet only inserts), each entry has its timeout, and a second run changes nothing.
[Trait("Category", "Integration")]
public sealed class ClaudeCodeSettingsTests : IAsyncLifetime
{
    private const string SettingsPath = ".claude/settings.json";

    private TempRepository repository = null!;

    public async ValueTask InitializeAsync() => repository = await TempRepository.CreateAsync();

    public ValueTask DisposeAsync()
    {
        repository.Dispose();
        return ValueTask.CompletedTask;
    }

    // Four-space indentation, with an existing PostToolUse hook of another tool.
    private const string FourSpaceSettingsWithAPrettierHook =
        "{\n    \"permissions\": {\n        \"allow\": [\"Bash(npm test)\"]\n    },\n    \"hooks\": {\n        \"PostToolUse\": [\n            {\n                \"matcher\": \"Write\",\n                \"hooks\": [{\"type\": \"command\", \"command\": \"prettier --write\"}]\n            }\n        ]\n    }\n}\n";

    public static TheoryData<string> ExistingSettings =>
    [
        FourSpaceSettingsWithAPrettierHook,
        // CRLF and tabs, no hooks yet.
        "{\r\n\t\"model\": \"opus\"\r\n}\r\n",
        // One line, no final line break.
        "{\"env\":{\"A\":\"1\"}}",
        // Empty object, a byte order mark, a comment and non-ASCII text.
        "\uFEFF{\n  // team settings\n  \"outputStyle\": \"Erklärend\",\n  \"hooks\": {}\n}\n",
        "{}",
        // An event Tenet uses already has another hook; another event with an empty list.
        "{\n  \"hooks\": {\n    \"Stop\": [\n      { \"hooks\": [ { \"type\": \"command\", \"command\": \"say done\" } ] }\n    ],\n    \"SessionStart\": []\n  }\n}\n",
    ];

    [Theory]
    [MemberData(nameof(ExistingSettings))]
    public async Task FR16_ExistingSettings_AreKeptAndTenetsEntriesAreInserted(string existing)
    {
        repository.Write(SettingsPath, existing);

        var run = await InitRun.RunAsync(repository);

        Assert.True(run.ExitCode == 0, run.ToString());
        var updated = repository.Read(SettingsPath);
        TextAssert.OnlyInserted(existing, updated);
        AssertTenetEntries(updated);
        Assert.Equal(existing.Contains("\r\n", StringComparison.Ordinal), updated.Contains("\r\n", StringComparison.Ordinal));

        var before = repository.Snapshot();
        var second = await InitRun.RunAsync(repository);
        Assert.True(second.ExitCode == 0, second.ToString());
        Assert.Equal(before, repository.Snapshot());
    }

    [Fact]
    public async Task FR16_ExistingHooksOfOtherToolsAreKept()
    {
        repository.Write(SettingsPath, FourSpaceSettingsWithAPrettierHook);

        await InitRun.RunAsync(repository);

        using var settings = JsonDocument.Parse(repository.Read(SettingsPath));
        var postToolUse = settings.RootElement.GetProperty("hooks").GetProperty("PostToolUse").EnumerateArray().ToList();
        Assert.Equal(2, postToolUse.Count);
        Assert.Equal("prettier --write", postToolUse[0].GetProperty("hooks")[0].GetProperty("command").GetString());
        Assert.Equal("Bash(npm test)", settings.RootElement.GetProperty("permissions").GetProperty("allow")[0].GetString());
    }

    [Fact]
    public async Task FR16_EntryTenetAlreadyHas_IsNotAddedAgain()
    {
        const string existing =
            "{\"hooks\":{\"Stop\":[{\"hooks\":[{\"type\":\"command\",\"command\":\"tenet hook claude-code stop\",\"timeout\":2}]}]}}";
        repository.Write(SettingsPath, existing);

        await InitRun.RunAsync(repository);

        using var settings = JsonDocument.Parse(repository.Read(SettingsPath));
        Assert.Single(settings.RootElement.GetProperty("hooks").GetProperty("Stop").EnumerateArray());
        TextAssert.InsertedOnce(existing, repository.Read(SettingsPath));
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("[1, 2]")]
    [InlineData("{\"hooks\": [] }")]
    [InlineData("{\"hooks\": {\"Stop\": {}}}")]
    [InlineData("{\"a\": 1,}")]
    [InlineData("")]
    public async Task FR16_SettingsTenetCannotEditSafely_AreLeftAloneAndReported(string existing)
    {
        repository.Write(SettingsPath, existing);

        var run = await InitRun.RunAsync(repository);

        Assert.Equal(1, run.ExitCode);
        Assert.Equal(existing, repository.Read(SettingsPath));
        Assert.Contains(".claude/settings.json", run.Error, StringComparison.Ordinal);
        Assert.True(repository.Exists(".git/hooks/pre-commit"));
    }

    // JSON.parse keeps the last of two members with the same name, so an insertion into the first would be dead text.
    [Theory]
    [InlineData("{\"hooks\": {}, \"hooks\": {}}")]
    [InlineData("{\"model\": \"a\", \"model\": \"b\"}")]
    [InlineData("{\"hooks\": {\"Stop\": [], \"Stop\": []}}")]
    [InlineData("{\"hooks\": {\"Stop\": [{\"hooks\": [], \"hooks\": []}]}}")]
    [InlineData("{\"hooks\": {\"Stop\": [{\"hooks\": [{\"command\": \"a\", \"command\": \"b\"}]}]}}")]
    public async Task FR16_SettingsWithDuplicateMemberNames_AreLeftAloneAndReported(string existing)
    {
        repository.Write(SettingsPath, existing);

        var run = await InitRun.RunAsync(repository);

        Assert.Equal(1, run.ExitCode);
        Assert.Equal(existing, repository.Read(SettingsPath));
        Assert.Contains("more than once", run.Error, StringComparison.Ordinal);
    }

    // T1.16 review: the duplicate name is not repeated, so a name holding terminal control text cannot forge output.
    [Fact]
    public async Task FR16_DuplicateNameWithControlText_IsNotPrinted()
    {
        const string Key = "\\u001b[31mX\\ntenet init: ok: forged";
        repository.Write(SettingsPath, $"{{\"{Key}\": 1, \"{Key}\": 2}}");

        var run = await InitRun.RunAsync(repository);

        Assert.Equal(1, run.ExitCode);
        Assert.DoesNotContain('\u001b', run.Output + run.Error);
        Assert.DoesNotContain("forged", run.Output + run.Error, StringComparison.Ordinal);
    }

    // An entry with Tenet's command that is not exactly what Tenet writes is reported and left as it is: no second
    // entry is added for that event, and the other events are still added.
    [Theory]
    [InlineData("{\"hooks\": {\"Stop\": [{\"hooks\": [{\"type\": \"command\", \"command\": \"tenet hook claude-code stop\"}]}]}}", "Stop")]
    [InlineData("{\"hooks\": {\"Stop\": [{\"hooks\": [{\"type\": \"command\", \"command\": \"tenet hook claude-code stop\", \"timeout\": 5}]}]}}", "Stop")]
    [InlineData("{\"hooks\": {\"Stop\": [{\"hooks\": [{\"type\": \"command\", \"command\": \"tenet hook claude-code stop \", \"timeout\": 2}]}]}}", "Stop")]
    [InlineData("{\"hooks\": {\"Stop\": [{\"hooks\": [{\"type\": \"command\", \"command\": \"tenet hook claude-code stop\", \"timeout\": \"2\"}]}]}}", "Stop")]
    [InlineData("{\"hooks\": {\"PostToolUse\": [{\"matcher\": \"Write\", \"hooks\": [{\"type\": \"command\", \"command\": \"tenet hook claude-code post-tool-use\", \"timeout\": 2}]}]}}", "PostToolUse")]
    [InlineData("{\"hooks\": {\"Stop\": [{\"matcher\": \"\", \"hooks\": [{\"type\": \"command\", \"command\": \"tenet hook claude-code stop\", \"timeout\": 2}]}]}}", "Stop")]
    [InlineData("{\"hooks\": {\"PreToolUse\": [{\"matcher\": \"Bash|Edit|Write\", \"hooks\": [{\"type\": \"command\", \"command\": \"tenet hook claude-code pre-tool-use\", \"timeout\": 2}]}]}}", "PreToolUse")]
    public async Task FR16_TenetEntryThatDiffersFromWhatTenetWrites_IsReportedNotEditedOrDuplicated(string existing, string hookEvent)
    {
        repository.Write(SettingsPath, existing);

        var run = await InitRun.RunAsync(repository);

        Assert.Equal(1, run.ExitCode);
        Assert.Contains(hookEvent, run.Error, StringComparison.Ordinal);
        var updated = repository.Read(SettingsPath);
        TextAssert.OnlyInserted(existing, updated);
        using var before = JsonDocument.Parse(existing);
        using var after = JsonDocument.Parse(updated);
        Assert.Equal(
            before.RootElement.GetProperty("hooks").GetProperty(hookEvent).GetRawText(),
            after.RootElement.GetProperty("hooks").GetProperty(hookEvent).GetRawText());
        Assert.Equal(5, after.RootElement.GetProperty("hooks").EnumerateObject().Count());
    }

    [Fact]
    public async Task FR16_LooseTenetEntryBesideAnExactOne_IsStillReported()
    {
        const string existing =
            "{\"hooks\": {\"Stop\": [{\"hooks\": [{\"type\": \"command\", \"command\": \"tenet hook claude-code stop\", \"timeout\": 2}]}, "
            + "{\"hooks\": [{\"type\": \"command\", \"command\": \"tenet hook claude-code stop\"}]}]}}";
        repository.Write(SettingsPath, existing);

        var run = await InitRun.RunAsync(repository);

        Assert.Equal(1, run.ExitCode);
        Assert.Contains("Stop", run.Error, StringComparison.Ordinal);
        using var before = JsonDocument.Parse(existing);
        using var after = JsonDocument.Parse(repository.Read(SettingsPath));
        Assert.Equal(
            before.RootElement.GetProperty("hooks").GetProperty("Stop").GetRawText(),
            after.RootElement.GetProperty("hooks").GetProperty("Stop").GetRawText());
    }

    [Fact]
    public async Task FR16_ClaudeFolderIsALink_NothingIsWrittenThroughIt()
    {
        // A repository could point .claude at the user's own Claude folder; init must not write there (R-SEC-6).
        var userClaude = Directory.CreateDirectory(Path.Combine(repository.Outside, "fake-home-claude")).FullName;
        File.WriteAllText(Path.Combine(userClaude, "settings.json"), "{}");
        TestLinks.Directory(repository.PathOf(".claude"), userClaude);

        var run = await InitRun.RunAsync(repository);

        Assert.Equal(1, run.ExitCode);
        Assert.Equal("{}", File.ReadAllText(Path.Combine(userClaude, "settings.json")));
        Assert.Single(Directory.GetFileSystemEntries(userClaude));
    }

    [Fact]
    public async Task FR16_NewSettingsFile_IsTwoSpaceJsonWithLfLineEnds()
    {
        await InitRun.RunAsync(repository);

        var created = repository.Read(SettingsPath);
        Assert.StartsWith("{\n  \"hooks\": {\n    \"SessionStart\": [\n", created);
        Assert.EndsWith("\n}\n", created);
        Assert.DoesNotContain('\r', created);
        AssertTenetEntries(created);
    }

    private static void AssertTenetEntries(string json)
    {
        using var settings = JsonDocument.Parse(
            Encoding.UTF8.GetBytes(json.TrimStart('\uFEFF')), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip });
        var hooks = settings.RootElement.GetProperty("hooks");
        foreach (var (name, command) in new[]
                 {
                     ("SessionStart", "tenet hook claude-code session-start"), ("PostModelSwitch", "tenet hook claude-code model-switch"),
                     ("PreToolUse", "tenet hook claude-code pre-tool-use"),
                     ("PostToolUse", "tenet hook claude-code post-tool-use"), ("Stop", "tenet hook claude-code stop"),
                 })
        {
            var tenet = hooks.GetProperty(name).EnumerateArray()
                .SelectMany(group => group.GetProperty("hooks").EnumerateArray())
                .Where(handler => handler.GetProperty("command").GetString() == command)
                .ToList();
            var entry = Assert.Single(tenet);
            Assert.Equal(2, entry.GetProperty("timeout").GetInt32());
        }
    }
}
