using System.Text.Json;
using Tenet.Cli.Init;
using Tenet.Cli.Tests.RuleFiles;
using Tenet.Core.Config;
using Tenet.Core.Handoff;
using Tenet.Core.Init;
using Tenet.Core.Results;

namespace Tenet.Cli.Tests.Init;

// SPEC.md §2 and §7.11 (FR-16): what `tenet init` writes in a repository with no hook manager, and that a second run
// changes nothing. The hook-manager cases are in GitHookManagerTests, the tool hook config in ClaudeCodeSettingsTests.
[Trait("Category", "Integration")]
public sealed class InitTests : IAsyncLifetime
{
    private TempRepository repository = null!;

    public async ValueTask InitializeAsync() => repository = await TempRepository.CreateAsync();

    public ValueTask DisposeAsync()
    {
        repository.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task FR16_FreshRepository_WritesEveryPartAndExitsZero()
    {
        var run = await InitRun.RunAsync(repository);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("", run.Error);
        Assert.True(new YamlRepoConfig(repository.Root).Load().IsSuccess);
        Assert.Equal(".tenet/tenet.db*\n.tenet/logs/\n.tenet/installed.yml\n.tenet/HANDOFF.md\n", repository.Read(".gitignore"));
        Assert.StartsWith("<!-- tenet:begin (generated; do not edit by hand) -->\n## Project rules (enforced by Tenet)\n", repository.Read("AGENTS.md"));
        Assert.EndsWith("Current progress for a new session: .tenet/HANDOFF.md\n<!-- tenet:end -->\n", repository.Read("AGENTS.md"));
        Assert.Equal("@AGENTS.md\n", repository.Read("CLAUDE.md"));
        Assert.True(repository.Exists(".claude/settings.json"));
        Assert.Equal("#!/bin/sh\ntenet hook git pre-commit || exit $? # tenet\n", repository.Read(".git/hooks/pre-commit"));
        Assert.Equal("#!/bin/sh\ntenet hook git post-commit # tenet\n", repository.Read(".git/hooks/post-commit"));
    }

    [Fact]
    public async Task FR16_RunTwice_SecondRunChangesNothing()
    {
        await InitRun.RunAsync(repository);
        var afterFirst = repository.Snapshot();
        var userConfig = File.ReadAllBytes(repository.UserConfigFile);

        var second = await InitRun.RunAsync(repository);

        Assert.True(second.ExitCode == 0, second.ToString());
        Assert.Equal(afterFirst, repository.Snapshot());
        Assert.Equal(userConfig, File.ReadAllBytes(repository.UserConfigFile));
        Assert.DoesNotContain("tenet init: added:", second.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR16_HookScripts_HaveLfLineEndsOnlyAndAreExecutable()
    {
        await InitRun.RunAsync(repository);

        foreach (var hook in new[] { "pre-commit", "post-commit" })
        {
            var path = repository.PathOf(Path.Combine(".git", "hooks", hook));
            Assert.DoesNotContain((byte)'\r', File.ReadAllBytes(path));
            if (!OperatingSystem.IsWindows())
            {
                Assert.True(File.GetUnixFileMode(path).HasFlag(UnixFileMode.UserExecute), $"{hook} is not executable.");
            }
        }
    }

    [Fact]
    public async Task FR16_ExistingPreCommitScript_IsKeptAndTenetGoesRightAfterTheInterpreterLine()
    {
        const string existing = "#!/bin/sh\r\nnpm test\r\n";
        repository.Write(".git/hooks/pre-commit", existing);

        var run = await InitRun.RunAsync(repository);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal("#!/bin/sh\r\ntenet hook git pre-commit || exit $? # tenet\nnpm test\r\n", repository.Read(".git/hooks/pre-commit"));
        Assert.Equal(existing, TextAssert.RemoveMarkedLines(repository.Read(".git/hooks/pre-commit")));
    }

    [Fact]
    public async Task FR16_ExistingScriptInAnotherLanguage_IsLeftAloneAndReported()
    {
        const string python = "#!/usr/bin/env python3\nimport sys\nsys.exit(0)\n";
        repository.Write(".git/hooks/pre-commit", python);

        var run = await InitRun.RunAsync(repository);

        Assert.Equal(1, run.ExitCode);
        Assert.Equal(python, repository.Read(".git/hooks/pre-commit"));
        Assert.Contains("tenet hook git pre-commit", run.Error, StringComparison.Ordinal);
        Assert.Equal("#!/bin/sh\ntenet hook git post-commit # tenet\n", repository.Read(".git/hooks/post-commit"));
    }

    [Fact]
    public async Task FR16_UserConfig_IsCreatedWithProviderNoneAndLoads()
    {
        var run = await InitRun.RunAsync(repository);

        var config = new YamlUserConfig(repository.UserConfigFile).Load();
        Assert.True(config.IsSuccess, config.IsSuccess ? null : config.Error.Message);
        Assert.Equal(LlmProvider.None, config.Value.Llm.Provider);
        Assert.Contains("llm.provider", run.Output, StringComparison.Ordinal);
    }

    // SPEC.md §5.1 (DECISIONS P2-11): the written user config carries SPEC's comment for base_url.
    [Fact]
    public async Task FR16_UserConfig_CarriesSpecsCommentForBaseUrl()
    {
        await InitRun.RunAsync(repository);

        Assert.Contains(
            "  base_url: \"\"               # required for openai-compatible and azure-openai; optional for ollama and gateways\n",
            File.ReadAllText(repository.UserConfigFile),
            StringComparison.Ordinal);
    }

    // SPEC.md §5.1 (DECISIONS P2-27): the written user config says api_key_env is required for openai-compatible.
    [Fact]
    public async Task FR16_UserConfig_CarriesSpecsCommentForApiKeyEnv()
    {
        await InitRun.RunAsync(repository);

        Assert.Contains(
            "  api_key_env: \"\"            # name of the environment variable that holds the key; required for openai-compatible\n",
            File.ReadAllText(repository.UserConfigFile),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR16_ExistingUserConfig_IsNotTouched()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(repository.UserConfigFile)!);
        const string mine = "version: 1\nllm:\n  provider: ollama\n  small_model: a\n  strong_model: b\n";
        File.WriteAllText(repository.UserConfigFile, mine);

        await InitRun.RunAsync(repository);

        Assert.Equal(mine, File.ReadAllText(repository.UserConfigFile));
    }

    [Fact]
    public async Task FR16_ExistingRepoConfig_IsKeptAndItsHookSwitchesAreObeyed()
    {
        const string config = "version: 1\nhooks:\n  claude_code: false\n  pre_commit: false\nhandoff:\n  commit: true\n";
        repository.Write(".tenet/config.yml", config);

        var run = await InitRun.RunAsync(repository);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Equal(config, repository.Read(".tenet/config.yml"));
        Assert.False(repository.Exists(".claude/settings.json"));
        Assert.False(repository.Exists(".git/hooks/pre-commit"));
        Assert.True(repository.Exists(".git/hooks/post-commit"));
        Assert.DoesNotContain("HANDOFF.md", repository.Read(".gitignore"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR16_InvalidRepoConfig_ExitsTwoAndWritesNothingElse()
    {
        repository.Write(".tenet/config.yml", "version: 1\nllm:\n  provider: openai\n");

        var run = await InitRun.RunAsync(repository);

        Assert.Equal(2, run.ExitCode);
        Assert.Contains("not allowed in the repo config", run.Error, StringComparison.Ordinal);
        Assert.False(repository.Exists("AGENTS.md"));
        Assert.False(repository.Exists(".gitignore"));
        Assert.False(repository.Exists(".git/hooks/pre-commit"));
        Assert.False(File.Exists(repository.UserConfigFile));
        Assert.False(repository.Exists(".tenet/installed.yml"));
    }

    [Fact]
    public async Task FR16_NoHooks_WritesNoToolOrGitHook()
    {
        var run = await InitRun.RunAsync(repository, noHooks: true);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.False(repository.Exists(".claude/settings.json"));
        Assert.False(repository.Exists(".git/hooks/pre-commit"));
        Assert.False(repository.Exists(".git/hooks/post-commit"));
        Assert.True(repository.Exists("AGENTS.md"));
        Assert.True(repository.Exists(".tenet/config.yml"));
    }

    [Fact]
    public async Task FR16_EndsWithTheTrustNotice()
    {
        var run = await InitRun.RunAsync(repository);

        var last = run.Output.TrimEnd().Split('\n')[^1];
        Assert.Contains("trust this folder or review the new hooks", last, StringComparison.Ordinal);
        Assert.Contains("managed-hooks-only", last, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR16_ExistingGitignoreAgentsAndClaudeFiles_AreKeptAndAddedTo()
    {
        repository.Write(".gitignore", "bin/\r\nobj/");
        repository.Write("AGENTS.md", "# Our rules\n\nBe nice.");
        repository.Write("CLAUDE.md", "Read the docs.\n");

        await InitRun.RunAsync(repository);

        Assert.Equal("bin/\r\nobj/\r\n.tenet/tenet.db*\r\n.tenet/logs/\r\n.tenet/installed.yml\r\n.tenet/HANDOFF.md", repository.Read(".gitignore"));
        Assert.StartsWith("# Our rules\n\nBe nice.\n\n<!-- tenet:begin", repository.Read("AGENTS.md"));
        Assert.Equal("Read the docs.\n@AGENTS.md\n", repository.Read("CLAUDE.md"));
    }

    [Fact]
    public async Task FR16_AgentsBlock_OnlyTheTextBetweenTheMarkersIsReplaced()
    {
        repository.Write("AGENTS.md", "top\n<!-- tenet:begin (generated; do not edit by hand) -->\nold text\n<!-- tenet:end -->\nbottom\n");

        await InitRun.RunAsync(repository);

        var agents = repository.Read("AGENTS.md");
        Assert.StartsWith("top\n<!-- tenet:begin", agents);
        Assert.EndsWith("<!-- tenet:end -->\nbottom\n", agents);
        Assert.DoesNotContain("old text", agents, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR16_AgentsFileWithOnlyOneMarker_IsLeftAloneAndReported()
    {
        const string broken = "top\n<!-- tenet:begin (generated; do not edit by hand) -->\nno end\n";
        repository.Write("AGENTS.md", broken);

        var run = await InitRun.RunAsync(repository);

        Assert.Equal(1, run.ExitCode);
        Assert.Equal(broken, repository.Read("AGENTS.md"));
    }

    [Fact]
    public async Task FR16_SettingsJsonWritten_HasEveryEntryWithItsTimeout()
    {
        await InitRun.RunAsync(repository);

        using var settings = JsonDocument.Parse(repository.Read(".claude/settings.json"));
        var hooks = settings.RootElement.GetProperty("hooks");
        foreach (var (name, matcher, command) in new[]
                 {
                     ("SessionStart", (string?)null, "tenet hook claude-code session-start"),
                     ("PostModelSwitch", null, "tenet hook claude-code model-switch"),
                     ("PreToolUse", "Bash|PowerShell|Edit|Write", "tenet hook claude-code pre-tool-use"),
                     ("PostToolUse", "Edit|Write", "tenet hook claude-code post-tool-use"),
                     ("Stop", null, "tenet hook claude-code stop"),
                 })
        {
            var group = Assert.Single(hooks.GetProperty(name).EnumerateArray());
            Assert.Equal(matcher, group.TryGetProperty("matcher", out var m) ? m.GetString() : null);
            var handler = Assert.Single(group.GetProperty("hooks").EnumerateArray());
            Assert.Equal("command", handler.GetProperty("type").GetString());
            Assert.Equal(command, handler.GetProperty("command").GetString());
            Assert.Equal(2, handler.GetProperty("timeout").GetInt32());
        }
    }

    // T1.15-g, SPEC.md §5.5: from T3.10 init lists the approved rules in warn or block mode.
    [Fact]
    public async Task FR16_ApprovedRules_AreListedInTheAgentsBlock()
    {
        repository.Write(".tenet/rules/a-rule.yml", YamlRuleFileStoreTests.RuleText("a-rule"));
        repository.Write(".tenet/rules/off-rule.yml", YamlRuleFileStoreTests.RuleText("off-rule").Replace("mode: warn", "mode: off", StringComparison.Ordinal));

        var run = await InitRun.RunAsync(repository);

        Assert.True(run.ExitCode == 0, run.ToString());
        var agents = repository.Read("AGENTS.md");
        Assert.Contains("## Project rules (enforced by Tenet)\n- [a-rule] No direct database calls in routes.\n\nMessages", agents, StringComparison.Ordinal);
        Assert.DoesNotContain("off-rule", agents, StringComparison.Ordinal);
    }

    // T3.10 review: rule files that did not load are counted in one note, without their names (repository text).
    [Fact]
    public async Task FR16_RuleFilesThatDoNotLoad_AreCountedInANote()
    {
        repository.Write(".tenet/rules/a-rule.yml", YamlRuleFileStoreTests.RuleText("a-rule"));
        repository.Write(".tenet/rules/broken-one.yml", "id: broken-one\n");
        repository.Write(".tenet/rules/broken-two.yml", "id: broken-two\n");

        var run = await InitRun.RunAsync(repository);

        Assert.True(run.ExitCode == 0, run.ToString());
        Assert.Contains("tenet init: note: 2 rule file(s) did not load; run `tenet doctor`.", run.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("broken", run.Output + run.Error, StringComparison.Ordinal);
        Assert.Contains("- [a-rule] ", repository.Read("AGENTS.md"), StringComparison.Ordinal);
    }

    // InstallAsync never reports NotInstalled; the step treats it as a bug rather than as "already has the block".
    [Fact]
    public async Task AgentsBlockStep_NotInstalledFromInstall_Throws()
    {
        await InitRun.RunAsync(repository);
        var step = new AgentsBlockStep(_ => Result<IAgentsBlockWriter>.Success(new NotInstalledWriter()));
        var context = new InitContext(repository.Root, new YamlRepoConfig(repository.Root).Load().Value, NoHooks: false);

        await Assert.ThrowsAsync<InvalidOperationException>(() => step.RunAsync(context, TestContext.Current.CancellationToken));
    }

    private sealed class NotInstalledWriter : IAgentsBlockWriter
    {
        private static readonly Task<Result<AgentsBlockWrite>> NotInstalled =
            Task.FromResult(Result<AgentsBlockWrite>.Success(new AgentsBlockWrite(AgentsBlockOutcome.NotInstalled, 0)));

        public Task<Result<AgentsBlockWrite>> UpdateAsync(CancellationToken cancellationToken) => NotInstalled;

        public Task<Result<AgentsBlockWrite>> InstallAsync(CancellationToken cancellationToken) => NotInstalled;
    }

    // DECISIONS P3-10 (b): a repeated marker leaves Tenet unable to tell which block is its own.
    [Theory]
    [InlineData("<!-- tenet:begin (generated; do not edit by hand) -->\na\n<!-- tenet:end -->\n<!-- tenet:begin (generated; do not edit by hand) -->\nb\n<!-- tenet:end -->\n")]
    [InlineData("<!-- tenet:begin (generated; do not edit by hand) -->\na\n<!-- tenet:end -->\n<!-- tenet:end -->\n")]
    [InlineData("top\r<!-- tenet:begin (generated; do not edit by hand) -->\rold\r<!-- tenet:end -->\r")]
    [InlineData("Our rules\rUse tabs.\r")]
    public async Task FR16_AgentsFileWithARepeatedMarkerOrABareCarriageReturn_IsLeftAloneAndReported(string broken)
    {
        repository.Write("AGENTS.md", broken);

        var run = await InitRun.RunAsync(repository);

        Assert.Equal(1, run.ExitCode);
        Assert.Contains("by hand", run.Error, StringComparison.Ordinal);
        Assert.Equal(broken, repository.Read("AGENTS.md"));
    }
}
