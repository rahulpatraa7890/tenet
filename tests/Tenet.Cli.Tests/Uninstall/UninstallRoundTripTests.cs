using Tenet.Cli.Tests.Init;

namespace Tenet.Cli.Tests.Uninstall;

// FR-20 acceptance (SPEC.md §7.15, §9): after `tenet init` and then `tenet uninstall`, hook configs and git hooks are
// byte for byte what they were before init, and files and folders init created (as .tenet/installed.yml records them)
// are gone. Every hook manager and file shape init handles is run through the real object graph.
[Trait("Category", "Integration")]
public sealed class UninstallRoundTripTests : IAsyncLifetime
{
    private const string SettingsPath = ".claude/settings.json";

    private TempRepository repository = null!;

    public async ValueTask InitializeAsync() => repository = await TempRepository.CreateAsync();

    public ValueTask DisposeAsync()
    {
        repository.Dispose();
        return ValueTask.CompletedTask;
    }

    public static TheoryData<string> ExistingScripts =>
    [
        "#!/bin/sh\necho hi\n",
        "#!/bin/sh\necho hi",
        "#!/bin/sh",
        "#!/bin/sh\r\necho hi\r\n",
        "﻿#!/bin/sh\necho hi\n",
        "echo hi\n",
        "",
        "#!/usr/bin/env bash\nset -e\nexit 0\n",
    ];

    public static TheoryData<string> ExistingSettings =>
    [
        // Four-space indentation, with an existing PostToolUse hook of another tool.
        "{\n    \"permissions\": {\n        \"allow\": [\"Bash(npm test)\"]\n    },\n    \"hooks\": {\n        \"PostToolUse\": [\n            {\n                \"matcher\": \"Write\",\n                \"hooks\": [{\"type\": \"command\", \"command\": \"prettier --write\"}]\n            }\n        ]\n    }\n}\n",
        // CRLF and tabs, no hooks yet.
        "{\r\n\t\"model\": \"opus\"\r\n}\r\n",
        // One line, no final line break.
        "{\"env\":{\"A\":\"1\"}}",
        // Empty object, a byte order mark, a comment and non-ASCII text.
        "﻿{\n  // team settings\n  \"outputStyle\": \"Erklärend\",\n  \"hooks\": {}\n}\n",
        "{}",
        "{\n}\n",
        // An empty hooks object, and an empty event list, the developer had before init (T1.17-i): they stay, because
        // installed.yml does not say init created them.
        "{\n  \"hooks\": {\n  }\n}\n",
        "{\n  \"hooks\": {\n    \"Stop\": [\n    ]\n  }\n}\n",
        "{\n  \"hooks\": {\n    \"Stop\": [\n    ],\n    \"SessionStart\": [\n    ]\n  }\n}\n",
        // An event Tenet uses already has another hook; another event with an empty list.
        "{\n  \"hooks\": {\n    \"Stop\": [\n      { \"hooks\": [ { \"type\": \"command\", \"command\": \"say done\" } ] }\n    ],\n    \"SessionStart\": []\n  }\n}\n",
        // A byte order mark, CRLF, tabs and a comment, with hooks of another tool on two of Tenet's events.
        "﻿{\r\n\t// shared\r\n\t\"hooks\": {\r\n\t\t\"SessionStart\": [\r\n\t\t\t{ \"hooks\": [ { \"type\": \"command\", \"command\": \"echo start\" } ] }\r\n\t\t],\r\n\t\t\"PostToolUse\": [\r\n\t\t\t{\r\n\t\t\t\t\"matcher\": \"Edit\",\r\n\t\t\t\t\"hooks\": [ { \"type\": \"command\", \"command\": \"fmt\" } ]\r\n\t\t\t}\r\n\t\t]\r\n\t},\r\n\t\"model\": \"sonnet\"\r\n}\r\n",
    ];

    public static TheoryData<string> LefthookConfigs =>
    [
        "# team hooks\npre-commit:\n  parallel: true\n  commands:\n    lint:\n      glob: \"*.{js,ts}\"\n      run: npx eslint {staged_files}\n\npre-push:\n  commands:\n    test:\n      run: npm test\n",
        "post-commit:\n    parallel: true\npre-commit:\n    piped: true",
        "pre-commit:\r\n  commands:\r\n    lint:\r\n      run: npm run lint\r\n",
        "pre-push:\n  commands:\n    test:\n      run: npm test",
    ];

    public static TheoryData<string> PreCommitConfigs =>
    [
        "repos:\n-   repo: https://example.invalid/hooks\n    rev: v1.0.0\n    hooks:\n    -   id: trailing-whitespace\n",
        "default_stages: [pre-commit]\nrepos:\n  - repo: https://example.invalid/hooks\n    rev: v1.0.0\n    hooks:\n      - id: end-of-file-fixer\nci:\n  autofix: false\n",
        "repos:\n  - repo: local\n    hooks:\n      - id: x\n        name: x\n        entry: x\n        language: system",
        "",
        "minimum_pre_commit_version: '3.2.0'\n",
        "repos:\r\n  - repo: https://example.invalid/hooks\r\n    rev: v1.0.0\r\n    hooks:\r\n      - id: end-of-file-fixer\r\n",
    ];

    [Fact]
    public async Task FR20_FreshRepository_EverythingInitCreatedIsGone()
    {
        var before = RepositoryState.Capture(repository);

        await InitThenUninstallAsync();

        Assert.Equal(before, RepositoryState.Capture(repository));
        Assert.False(Directory.Exists(repository.PathOf(".claude")));
        Assert.False(repository.Exists(".git/hooks/pre-commit"));
        Assert.False(repository.Exists(".git/hooks/post-commit"));
    }

    [Theory]
    [MemberData(nameof(ExistingScripts))]
    public async Task FR20_ExistingGitHookScripts_AreRestoredByteForByte(string existing)
    {
        repository.Write(".git/hooks/pre-commit", existing);
        repository.Write(".git/hooks/post-commit", existing);

        await AssertRoundTripAsync();
    }

    [Theory]
    [InlineData(".husky/_", "npx lint-staged\n")]
    [InlineData(".husky", "#!/usr/bin/env sh\n. \"$(dirname -- \"$0\")/_/husky.sh\"\n\nnpx lint-staged\n")]
    [InlineData(".husky", "#!/bin/sh\n. \"$(dirname \"$0\")/_/husky.sh\"")]
    [InlineData(null, "npm test")]
    public async Task FR20_Husky_ScriptsAreRestoredAndTheCreatedOneIsGone(string? hooksPath, string existing)
    {
        if (hooksPath is not null)
        {
            await repository.GitAsync("config", "core.hooksPath", hooksPath);
        }

        repository.Write(".husky/pre-commit", existing);

        await AssertRoundTripAsync();
        Assert.False(repository.Exists(".husky/post-commit"));
    }

    [Theory]
    [MemberData(nameof(LefthookConfigs))]
    public async Task FR20_Lefthook_ConfigIsRestoredByteForByte(string config)
    {
        repository.Write("lefthook.yml", config);

        await AssertRoundTripAsync();
    }

    [Theory]
    [MemberData(nameof(PreCommitConfigs))]
    public async Task FR20_PreCommitFramework_ConfigIsRestoredByteForByte(string config)
    {
        repository.Write(".pre-commit-config.yaml", config);

        await AssertRoundTripAsync();
    }

    // init writes only the hooks the repo config turns on; uninstall finds them whichever they are.
    [Fact]
    public async Task FR20_OnlyPostCommitTurnedOn_LefthookIsRestored()
    {
        repository.Write(".tenet/config.yml", "version: 1\nhooks:\n  pre_commit: false\n");
        repository.Write("lefthook.yml", "pre-commit:\n  commands:\n    lint:\n      run: x\n");

        await AssertRoundTripAsync();
    }

    // In a core.hooksPath folder uninstall never deletes a file (SPEC.md §7.15): the script init created stays, with
    // only its #! line left, and the output says so.
    [Fact]
    public async Task FR20_CoreHooksPathInsideTheRepository_ScriptsAreRestoredAndNoFileIsDeleted()
    {
        await repository.GitAsync("config", "core.hooksPath", "tools/githooks");
        const string existing = "#!/usr/bin/env bash\nset -e\n./tools/check.sh\n";
        repository.Write("tools/githooks/pre-commit", existing);

        var run = await InitThenUninstallAsync();

        Assert.Equal(existing, repository.Read("tools/githooks/pre-commit"));
        Assert.Equal("#!/bin/sh\n", repository.Read("tools/githooks/post-commit"));
        Assert.Contains("Kept tools/githooks/post-commit", run.Output, StringComparison.Ordinal);
    }

    // init writes into the setup in use at the time; uninstall cleans every setup that holds Tenet's lines (SPEC.md
    // §7.15), so a hook manager added after init does not leave a line that calls a missing `tenet`.
    [Fact]
    public async Task FR20_HuskyAddedAfterInit_GitHooksAreStillCleaned()
    {
        var before = RepositoryState.Capture(repository);
        await InitRun.RunAsync(repository);
        repository.Write(".husky/pre-commit", "npm test\n");

        var run = await UninstallRun.RunAsync(repository);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.False(repository.Exists(".git/hooks/pre-commit"));
        Assert.False(repository.Exists(".git/hooks/post-commit"));
        Assert.Equal("npm test\n", repository.Read(".husky/pre-commit"));
        File.Delete(repository.PathOf(".husky/pre-commit"));
        Directory.Delete(repository.PathOf(".husky"));
        Assert.Equal(before, RepositoryState.Capture(repository));
    }

    [Fact]
    public async Task FR20_TwoManagersEachWithTenetsLines_BothAreRestored()
    {
        const string preCommitConfig = "repos:\n  - repo: https://example.invalid/hooks\n    rev: v1.0.0\n    hooks:\n      - id: end-of-file-fixer\n";
        const string lefthookConfig = "pre-commit:\n  commands:\n    lint:\n      run: x\n";
        repository.Write(".pre-commit-config.yaml", preCommitConfig);
        await InitRun.RunAsync(repository);
        repository.Write("lefthook.yml", lefthookConfig);
        await InitRun.RunAsync(repository);
        Assert.NotEqual(preCommitConfig, repository.Read(".pre-commit-config.yaml"));
        Assert.NotEqual(lefthookConfig, repository.Read("lefthook.yml"));

        var run = await UninstallRun.RunAsync(repository);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(preCommitConfig, repository.Read(".pre-commit-config.yaml"));
        Assert.Equal(lefthookConfig, repository.Read("lefthook.yml"));
    }

    [Theory]
    [MemberData(nameof(ExistingSettings))]
    public async Task FR20_ExistingClaudeSettings_AreRestoredByteForByte(string existing)
    {
        repository.Write(SettingsPath, existing);

        await AssertRoundTripAsync();
    }

    [Fact]
    public async Task FR20_ClaudeFolderWithoutSettings_TheCreatedFileIsGoneAndTheFolderKept()
    {
        repository.Write(".claude/commands/review.md", "Review the diff.\n");

        await AssertRoundTripAsync();
        Assert.False(repository.Exists(SettingsPath));
    }

    [Theory]
    [InlineData("# Agents\n\nUse tabs.\n")]
    [InlineData("# Agents\r\n\r\nUse tabs.\r\n")]
    [InlineData("")]
    public async Task FR20_ExistingAgentsFile_IsRestoredByteForByte(string existing)
    {
        repository.Write("AGENTS.md", existing);

        await InitThenUninstallAsync();

        Assert.Equal(existing, repository.Read("AGENTS.md"));
    }

    [Fact]
    public async Task FR20_AgentsFileInitCreated_IsLeftEmptyAndSaidSo()
    {
        var run = await InitThenUninstallAsync();

        Assert.Equal("", repository.Read("AGENTS.md"));
        Assert.Contains("AGENTS.md, which is empty now", run.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR20_RulesConfigsGitignoreAndClaudeInclude_AreKeptAndSaidSo()
    {
        repository.Write(".tenet/rules/no-console.yml", "id: no-console\n");
        await InitRun.RunAsync(repository);
        var kept = new[] { ".tenet/rules/no-console.yml", ".tenet/config.yml", ".gitignore", "CLAUDE.md" }.ToDictionary(path => path, repository.Read);
        var userConfig = File.ReadAllText(repository.UserConfigFile);

        var run = await UninstallRun.RunAsync(repository);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.All(kept, pair => Assert.Equal(pair.Value, repository.Read(pair.Key)));
        Assert.Equal(userConfig, File.ReadAllText(repository.UserConfigFile));
        Assert.Contains("Kept .tenet/rules/, the repo config .tenet/config.yml, your user config", run.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR20_UninstallTwice_SecondRunChangesNothing()
    {
        repository.Write(".git/hooks/pre-commit", "#!/bin/sh\necho hi\n");
        repository.Write(SettingsPath, "{\n  \"model\": \"opus\"\n}\n");
        await InitThenUninstallAsync();
        var before = RepositoryState.Capture(repository);
        var agents = repository.Read("AGENTS.md");

        var second = await UninstallRun.RunAsync(repository);

        Assert.True(second.ExitCode == 0, second.ToString());
        Assert.Equal(before, RepositoryState.Capture(repository));
        Assert.Equal(agents, repository.Read("AGENTS.md"));
        Assert.DoesNotContain("tenet uninstall: removed:", second.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR20_InitAgainAfterUninstall_RestoresAWorkingSetup()
    {
        await InitRun.RunAsync(repository);
        var installed = RepositoryState.Capture(repository);
        await UninstallRun.RunAsync(repository);

        var again = await InitRun.RunAsync(repository);

        Assert.True(again.ExitCode == 0, again.ToString());
        Assert.Equal(installed, RepositoryState.Capture(repository));
    }

    [Fact]
    public async Task FR20_Purge_DeletesTheDatabaseAndLogsOnly()
    {
        await InitRun.RunAsync(repository);
        repository.Write(".tenet/tenet.db", "db");
        repository.Write(".tenet/tenet.db-wal", "wal");
        repository.Write(".tenet/logs/tenet-20261126.log", "line\n");
        repository.Write(".tenet/rules/no-console.yml", "id: no-console\n");

        var run = await UninstallRun.RunAsync(repository, purge: true);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.False(repository.Exists(".tenet/tenet.db"));
        Assert.False(repository.Exists(".tenet/tenet.db-wal"));
        Assert.False(Directory.Exists(repository.PathOf(".tenet/logs")));
        Assert.True(repository.Exists(".tenet/rules/no-console.yml"));
        Assert.True(repository.Exists(".tenet/config.yml"));
    }

    [Fact]
    public async Task FR20_WithoutPurge_TheDatabaseAndLogsAreKept()
    {
        await InitRun.RunAsync(repository);
        repository.Write(".tenet/tenet.db", "db");
        repository.Write(".tenet/logs/tenet-20261126.log", "line\n");

        var run = await UninstallRun.RunAsync(repository);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.True(repository.Exists(".tenet/tenet.db"));
        Assert.True(repository.Exists(".tenet/logs/tenet-20261126.log"));
    }

    // The stale-flags case (owner decision 2026-11-26): uninstall clears the flag of each item it removes, so a file or an
    // empty block the developer adds afterwards is not taken for one a later init created.
    [Theory]
    [InlineData("{\n  \"hooks\": {\n  }\n}\n")]
    [InlineData("{\n  \"hooks\": {\n    \"Stop\": [\n    ]\n  }\n}\n")]
    [InlineData("{\n}\n")]
    public async Task FR20_InitUninstallThenTheDevelopersOwnFiles_ComeBackByteForByte(string settings)
    {
        await InitThenUninstallAsync();
        repository.Write(SettingsPath, settings);
        repository.Write(".git/hooks/pre-commit", "#!/bin/sh\n");

        await AssertRoundTripAsync();
    }

    [Fact]
    public async Task FR20_Uninstall_ClearsTheFlagsOfWhatItRemoved()
    {
        await InitThenUninstallAsync();

        var record = repository.Read(".tenet/installed.yml");
        Assert.Contains("version: 1", record, StringComparison.Ordinal);
        Assert.DoesNotContain(": true", record, StringComparison.Ordinal);
        Assert.DoesNotContain(Directory.EnumerateFiles(repository.PathOf(".tenet")), file => file.EndsWith(".tmp", StringComparison.Ordinal));

        var again = await UninstallRun.RunAsync(repository);
        Assert.True(again.ExitCode == 0, again.ToString());
        Assert.Equal(record, repository.Read(".tenet/installed.yml"));
    }

    private async Task AssertRoundTripAsync()
    {
        var before = RepositoryState.Capture(repository);

        await InitThenUninstallAsync();

        Assert.Equal(before, RepositoryState.Capture(repository));
    }

    // Init must really have changed a hook config or git hook, so the comparison afterwards proves the removal.
    private async Task<UninstallRun> InitThenUninstallAsync()
    {
        var before = RepositoryState.Capture(repository);
        var init = await InitRun.RunAsync(repository);
        Assert.True(init.ExitCode == 0, init.ToString());
        Assert.NotEqual(before, RepositoryState.Capture(repository));

        var uninstall = await UninstallRun.RunAsync(repository);
        Assert.True(uninstall.ExitCode == 0, uninstall.ToString());
        return uninstall;
    }
}
