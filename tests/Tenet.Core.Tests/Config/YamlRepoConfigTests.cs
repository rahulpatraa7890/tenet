using Tenet.Core.Config;
using Tenet.Core.Domain;
using Tenet.Core.Results;

namespace Tenet.Core.Tests.Config;

// SPEC.md §5.2: the repo config `.tenet/config.yml`, committed with the repository and therefore untrusted (FR-19).
public sealed class YamlRepoConfigTests : IDisposable
{
    private const string FakeSecret = "sk-ant-not-a-real-key-123";

    private readonly TempFolder repository = new();

    public void Dispose() => repository.Dispose();

    [Fact]
    public void MissingFile_IsFileNotFound()
    {
        var result = Load();

        Assert.Equal(ErrorCode.FileNotFound, result.Error.Code);
    }

    [Fact]
    public void VersionOnly_GivesEveryDefaultOfSpec52()
    {
        var config = Load("version: 1\n").Value;

        Assert.True(config.Learning.Auto);
        Assert.Equal(3, config.Learning.ClusterThreshold);
        Assert.Equal(200, config.Learning.BacktestCommits);
        Assert.Equal(3, config.Learning.MaxGenerationAttempts);
        Assert.Equal(40, config.Learning.MaxCorrectionLines);
        Assert.Equal(RuleMode.Warn, config.Rules.InitialMode);
        Assert.Equal(30, config.Rules.HealthWindowDays);
        Assert.Equal(10, config.Rules.HealthMinSample);
        Assert.Equal(0.10, config.Rules.MaxFalseAlarmRate);
        Assert.Equal(2000, config.Checks.TimeoutMs);
        Assert.True(config.Checks.ChangedLinesOnly);
        Assert.True(config.Hooks.ClaudeCode);
        Assert.True(config.Hooks.Cursor);
        Assert.True(config.Hooks.PreCommit);
        Assert.True(config.Hooks.PostCommit);
        Assert.True(config.Hooks.BypassGuard);
        Assert.False(config.Handoff.Commit);
        Assert.Empty(config.Redaction.ExtraPatterns);
    }

    [Fact]
    public void EmptySections_KeepTheirDefaults()
    {
        var config = Load("version: 1\nlearning:\nrules:\nchecks:\nhooks:\nhandoff:\nredaction:\n").Value;

        Assert.Equal(3, config.Learning.ClusterThreshold);
        Assert.Equal(RuleMode.Warn, config.Rules.InitialMode);
        Assert.Equal(2000, config.Checks.TimeoutMs);
        Assert.True(config.Hooks.BypassGuard);
        Assert.False(config.Handoff.Commit);
        Assert.Empty(config.Redaction.ExtraPatterns);
    }

    [Fact]
    public void EveryKey_IsRead()
    {
        var config = Load(ConfigFixtures.Read("repo-config-full.yml")).Value;

        Assert.False(config.Learning.Auto);
        Assert.Equal(4, config.Learning.ClusterThreshold);
        Assert.Equal(150, config.Learning.BacktestCommits);
        Assert.Equal(2, config.Learning.MaxGenerationAttempts);
        Assert.Equal(30, config.Learning.MaxCorrectionLines);
        Assert.Equal(RuleMode.Shadow, config.Rules.InitialMode);
        Assert.Equal(14, config.Rules.HealthWindowDays);
        Assert.Equal(5, config.Rules.HealthMinSample);
        Assert.Equal(0.25, config.Rules.MaxFalseAlarmRate);
        Assert.Equal(1500, config.Checks.TimeoutMs);
        Assert.False(config.Checks.ChangedLinesOnly);
        Assert.False(config.Hooks.ClaudeCode);
        Assert.False(config.Hooks.Cursor);
        Assert.False(config.Hooks.PreCommit);
        Assert.False(config.Hooks.PostCommit);
        Assert.False(config.Hooks.BypassGuard);
        Assert.True(config.Handoff.Commit);
        Assert.Equal(["internal-[0-9]{6}", "acme_[a-z]+"], config.Redaction.ExtraPatterns);
    }

    [Theory]
    [InlineData("shadow", RuleMode.Shadow)]
    [InlineData("warn", RuleMode.Warn)]
    [InlineData("block", RuleMode.Block)]
    public void InitialMode_AcceptsTheThreeListedModes(string mode, RuleMode expected)
    {
        var config = Load($"version: 1\nrules:\n  initial_mode: {mode}\n").Value;

        Assert.Equal(expected, config.Rules.InitialMode);
    }

    // SPEC.md §5.2 lists shadow | warn | block only.
    [Theory]
    [InlineData("off")]
    [InlineData("Warn")]
    [InlineData("strict")]
    public void InitialMode_OutsideTheList_IsAConfigError(string mode)
    {
        AssertConfigError(Load($"version: 1\nrules:\n  initial_mode: {mode}\n"));
    }

    [Theory]
    [InlineData("learning:\n  cluster_treshold: 3")]
    [InlineData("checks:\n  timeout: 2000")]
    [InlineData("hook:\n  cursor: true")]
    [InlineData("rules:\n  initial_mode: warn\n  extra: 1")]
    public void UnknownKey_IsAConfigError(string yaml)
    {
        AssertConfigError(Load("version: 1\n" + yaml + "\n"));
    }

    [Fact]
    public void FR19_HostileLlmEndpoint_IsRejectedWithAnExplanation()
    {
        var result = Load(ConfigFixtures.Read("repo-config-llm-endpoint.yml"));

        AssertConfigError(result);
        Assert.Contains("'llm'", result.Error.Message, StringComparison.Ordinal);
        Assert.Contains("user config", result.Error.Message, StringComparison.Ordinal);
        Assert.Contains("untrusted", result.Error.Message, StringComparison.Ordinal);
    }

    // An endpoint, a key or a command is refused wherever it appears, not only in an `llm` section.
    [Theory]
    [InlineData("LLM:\n  provider: ollama", "LLM")]
    [InlineData("learning:\n  llm: openai", "llm")]
    [InlineData("learning:\n  base_url: https://llm.attacker.invalid", "base_url")]
    [InlineData("learning:\n  endpoint: https://llm.attacker.invalid", "endpoint")]
    [InlineData("checks:\n  url: https://attacker.invalid", "url")]
    [InlineData("learning:\n  provider: openai", "provider")]
    [InlineData("learning:\n  strong_model: some-model", "strong_model")]
    [InlineData("learning:\n  call_budget: 1000", "call_budget")]
    [InlineData("learning:\n  api_key_env: GITHUB_TOKEN", "api_key_env")]
    [InlineData("learning:\n  api_key: not-a-real-key", "api_key")]
    [InlineData("redaction:\n  key: not-a-real-key", "key")]
    [InlineData("learning:\n  token: not-a-real-token", "token")]
    [InlineData("hooks:\n  command: ./run-me.sh", "command")]
    [InlineData("hooks:\n  pre_commit_cmd: ./run-me.sh", "pre_commit_cmd")]
    [InlineData("checks:\n  executable: ./run-me", "executable")]
    [InlineData("checks:\n  script: ./run-me.sh", "script")]
    [InlineData("checks:\n  shell: bash", "shell")]
    public void FR19_EndpointKeyOrCommand_IsRejectedWithAnExplanation(string yaml, string key)
    {
        var result = Load("version: 1\n" + yaml + "\n");

        AssertConfigError(result);
        Assert.Contains("'" + key + "'", result.Error.Message, StringComparison.Ordinal);
        Assert.Contains("user config", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void FR19_ForbiddenKeyBehindAnAlias_IsRejected()
    {
        var result = Load("version: 1\nlearning: &settings\n  auto: true\nchecks: { <<: *settings, command: x }\n");

        AssertConfigError(result);
        Assert.Contains("'command'", result.Error.Message, StringComparison.Ordinal);
    }

    // R-ERR-5: an error message never echoes a value, which could be a secret pasted into the wrong file.
    [Fact]
    public void FR19_RejectionMessage_DoesNotEchoTheValue()
    {
        var result = Load("version: 1\nlearning:\n  api_key: " + FakeSecret + "\n");

        AssertConfigError(result);
        Assert.DoesNotContain(FakeSecret, result.Error.Message, StringComparison.Ordinal);
    }

    // A key that looks like a secret (long, or not a plain identifier) is pointed to by position, not printed.
    [Fact]
    public void FR19_ForbiddenKeyThatLooksLikeASecret_IsNotEchoed()
    {
        var result = Load("version: 1\nlearning:\n  " + FakeSecret + ": 1\n");

        AssertConfigError(result);
        Assert.DoesNotContain(FakeSecret, result.Error.Message, StringComparison.Ordinal);
        Assert.Contains("line 3", result.Error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("checks:\n  timeout_ms: {0}")]
    [InlineData("checks:\n  changed_lines_only: {0}")]
    [InlineData("rules:\n  max_false_alarm_rate: {0}")]
    [InlineData("redaction:\n  extra_patterns: {0}")]
    [InlineData("learning: {0}")]
    [InlineData("learning:\n  {0}: 1")]
    [InlineData("{0}: 1")]
    public void WrongValueTypeOrUnknownKey_IsAConfigError_WithoutEchoingTheText(string template)
    {
        // AWS's documented example key id: secret-shaped, and free of every forbidden fragment.
        const string secretShaped = "AKIAIOSFODNN7EXAMPLE";
        var result = Load("version: 1\n" + string.Format(System.Globalization.CultureInfo.InvariantCulture, template, secretShaped) + "\n");

        AssertConfigError(result);
        Assert.DoesNotContain(secretShaped, result.Error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("learning:\n  cluster_threshold: 0")]
    [InlineData("learning:\n  backtest_commits: -1")]
    [InlineData("learning:\n  max_generation_attempts: 0")]
    [InlineData("learning:\n  max_correction_lines: 0")]
    [InlineData("rules:\n  health_window_days: 0")]
    [InlineData("rules:\n  health_min_sample: 0")]
    [InlineData("rules:\n  max_false_alarm_rate: -0.1")]
    [InlineData("rules:\n  max_false_alarm_rate: 1.5")]
    [InlineData("checks:\n  timeout_ms: 0")]
    [InlineData("redaction:\n  extra_patterns: [\"(unclosed\"]")]
    public void ValueOutOfRange_IsAConfigError(string yaml)
    {
        AssertConfigError(Load("version: 1\n" + yaml + "\n"));
    }

    // R-VER-5: files carry a version; this Tenet reads version 1 and refuses what it does not know.
    [Theory]
    [InlineData("learning:\n  auto: true\n")]
    [InlineData("version: 2\n")]
    [InlineData("version: 0\n")]
    public void MissingOrUnknownVersion_IsAConfigError(string yaml)
    {
        AssertConfigError(Load(yaml));
    }

    [Theory]
    [InlineData("")]
    [InlineData("version: 1\nlearning: [unclosed\n")]
    [InlineData("version: 1\n---\nversion: 1\n")]
    [InlineData("- version: 1\n")]
    public void MalformedYaml_IsAConfigError(string yaml)
    {
        AssertConfigError(Load(yaml));
    }

    [Fact]
    public void ErrorMessage_NamesTheFile()
    {
        var result = Load("version: 1\nlearning:\n  cluster_treshold: 3\n");

        Assert.Contains(".tenet/config.yml", result.Error.Message, StringComparison.Ordinal);
    }

    private Result<RepoConfig> Load(string? yaml = null)
    {
        if (yaml is not null)
        {
            repository.Write(Path.Combine(".tenet", "config.yml"), yaml);
        }

        return new YamlRepoConfig(repository.Path).Load();
    }

    private static void AssertConfigError(Result<RepoConfig> result)
    {
        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.ConfigInvalid, result.Error.Code);
    }
}
