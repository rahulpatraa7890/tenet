using Tenet.Cli.Tests.Init;

namespace Tenet.Cli.Tests.Uninstall;

// FR-20 when an item .tenet/installed.yml records is already gone (SPEC.md §7.15; owner decisions 2026-11-26): its flag
// is cleared, so a later init and uninstall decide on what that init created; every other flag stays as it was. An item
// behind a link is not "gone": it is refused as before and keeps its flag.
[Trait("Category", "Integration")]
public sealed class UninstallMissingItemTests : IAsyncLifetime
{
    private const string SettingsPath = ".claude/settings.json";
    private const string RecordPath = ".tenet/installed.yml";
    private const string TenetStop = "{\"hooks\": [{\"type\": \"command\", \"command\": \"tenet hook claude-code stop\", \"timeout\": 2}]}";

    private static readonly string[] ClaudeFlags =
    [
        "claude_settings_file", "claude_folder", "claude_hooks_object", "claude_session_start_list",
        "claude_post_model_switch_list", "claude_pre_tool_use_list", "claude_post_tool_use_list", "claude_stop_list",
    ];

    private TempRepository repository = null!;

    public async ValueTask InitializeAsync() => repository = await TempRepository.CreateAsync();

    public ValueTask DisposeAsync()
    {
        repository.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task FR20_RecordedGitHookAlreadyMissing_ItsFlagIsCleared_ThePresentOneIsStillRemoved()
    {
        await InitAsync();
        File.Delete(repository.PathOf(".git/hooks/post-commit"));

        var run = await UninstallRun.RunAsync(repository);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.False(repository.Exists(".git/hooks/pre-commit"));
        Assert.Contains(".git/hooks/post-commit, which tenet init created, is already gone.", run.Output, StringComparison.Ordinal);
        var flags = Flags();
        Assert.Equal("false", flags["git_pre_commit"]);
        Assert.Equal("false", flags["git_post_commit"]);
    }

    // Only the missing item's flag changes: a kept item keeps its flag.
    [Fact]
    public async Task FR20_MissingGitHookBesideAKeptOne_OnlyTheMissingOnesFlagIsCleared()
    {
        await InitAsync();
        File.AppendAllText(repository.PathOf(".git/hooks/pre-commit"), "echo mine\n");
        File.Delete(repository.PathOf(".git/hooks/post-commit"));

        var run = await UninstallRun.RunAsync(repository);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("#!/bin/sh\necho mine\n", repository.Read(".git/hooks/pre-commit"));
        var flags = Flags();
        Assert.Equal("true", flags["git_pre_commit"]);
        Assert.Equal("false", flags["git_post_commit"]);
    }

    [Fact]
    public async Task FR20_RecordedSettingsFileAlreadyMissing_ItsFlagsAreCleared()
    {
        await InitAsync();
        File.Delete(repository.PathOf(SettingsPath));

        var run = await UninstallRun.RunAsync(repository);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.False(Directory.Exists(repository.PathOf(".claude")));
        Assert.Contains($"{SettingsPath} is already gone", run.Output, StringComparison.Ordinal);
        var flags = Flags();
        Assert.All(ClaudeFlags, flag => Assert.Equal("false", flags[flag]));
    }

    [Fact]
    public async Task FR20_RecordedClaudeFolderAlreadyMissing_ItsFlagsAreCleared()
    {
        await InitAsync();
        Directory.Delete(repository.PathOf(".claude"), recursive: true);

        var run = await UninstallRun.RunAsync(repository);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Contains("The .claude folder, which tenet init created, is already gone.", run.Output, StringComparison.Ordinal);
        var flags = Flags();
        Assert.All(ClaudeFlags, flag => Assert.Equal("false", flags[flag]));
    }

    // Recorded event lists and a hooks object that are no longer in the file have their flags cleared; the file is
    // not changed for them, and a flag of an item uninstall keeps stays set.
    [Fact]
    public async Task FR20_RecordedBlocksAlreadyMissingFromTheSettings_TheirFlagsAreCleared()
    {
        const string Settings = "{\n  \"model\": \"opus\"\n}\n";
        repository.Write(SettingsPath, Settings);
        repository.Write(".git/hooks/pre-commit", "#!/bin/sh\necho mine\n");
        repository.Write(
            RecordPath,
            "version: 1\ngit_pre_commit: true\nclaude_hooks_object: true\nclaude_session_start_list: true\nclaude_stop_list: true\n");

        var run = await UninstallRun.RunAsync(repository);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(Settings, repository.Read(SettingsPath));
        Assert.Equal("#!/bin/sh\necho mine\n", repository.Read(".git/hooks/pre-commit"));
        var flags = Flags();
        Assert.Equal("true", flags["git_pre_commit"]);
        Assert.Equal("false", flags["claude_hooks_object"]);
        Assert.Equal("false", flags["claude_session_start_list"]);
        Assert.Equal("false", flags["claude_stop_list"]);
        Assert.Equal("false", flags["claude_settings_file"]);
    }

    // A recorded list that is gone is cleared; the present list and hooks object are still removed and cleared.
    [Fact]
    public async Task FR20_RecordedListAlreadyMissing_ThePresentBlocksAreStillRemovedAndCleared()
    {
        repository.Write(SettingsPath, "{\n  \"hooks\": {\n    \"Stop\": [\n      " + TenetStop + "\n    ]\n  }\n}\n");
        repository.Write(RecordPath, "version: 1\nclaude_hooks_object: true\nclaude_session_start_list: true\nclaude_stop_list: true\n");

        var run = await UninstallRun.RunAsync(repository);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.DoesNotContain("hooks", repository.Read(SettingsPath), StringComparison.Ordinal);
        var flags = Flags();
        Assert.Equal("false", flags["claude_hooks_object"]);
        Assert.Equal("false", flags["claude_session_start_list"]);
        Assert.Equal("false", flags["claude_stop_list"]);
    }

    // Behind a link the item only looks missing: the read is refused and the flag is kept, while a truly missing one is cleared.
    [Fact]
    public async Task FR20_RecordedItemsBehindALink_AreRefusedAndKeepTheirFlags()
    {
        var victim = Directory.CreateDirectory(Path.Combine(repository.Outside, "victim-husky")).FullName;
        TestLinks.Directory(repository.PathOf(".husky"), victim);
        repository.Write(RecordPath, "version: 1\nhusky_pre_commit: true\nhusky_post_commit: true\ngit_post_commit: true\n");

        var run = await UninstallRun.RunAsync(repository);

        Assert.Equal(1, run.ExitCode);
        Assert.Empty(Directory.EnumerateFileSystemEntries(victim));
        var flags = Flags();
        Assert.Equal("true", flags["husky_pre_commit"]);
        Assert.Equal("true", flags["husky_post_commit"]);
        Assert.Equal("false", flags["git_post_commit"]);
    }

    // A dangling junction at .claude is not a missing folder: it is refused and the Claude flags are kept.
    [Fact]
    public async Task FR20_ClaudeFolderIsADanglingLink_TheClaudeFlagsAreKept()
    {
        var victim = Directory.CreateDirectory(Path.Combine(repository.Outside, "victim-claude")).FullName;
        TestLinks.Directory(repository.PathOf(".claude"), victim);
        Directory.Delete(victim);
        repository.Write(RecordPath, "version: 1\nclaude_settings_file: true\nclaude_folder: true\nclaude_stop_list: true\n");

        var run = await UninstallRun.RunAsync(repository);

        Assert.Equal(1, run.ExitCode);
        Assert.NotNull(new DirectoryInfo(repository.PathOf(".claude")).LinkTarget);
        var flags = Flags();
        Assert.Equal("true", flags["claude_settings_file"]);
        Assert.Equal("true", flags["claude_folder"]);
        Assert.Equal("true", flags["claude_stop_list"]);
    }

    private async Task InitAsync()
    {
        var init = await InitRun.RunAsync(repository);
        Assert.True(init.ExitCode == 0, init.ToString());
    }

    // The record's flags by name, as uninstall left them.
    private Dictionary<string, string> Flags() =>
        repository.Read(RecordPath)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Split(':', 2))
            .ToDictionary(parts => parts[0].Trim(), parts => parts[1].Trim(), StringComparer.Ordinal);
}
