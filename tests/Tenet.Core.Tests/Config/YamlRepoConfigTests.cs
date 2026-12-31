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
        Assert.Equal(30, config.Learning.HistoryDays);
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
        Assert.Equal(90, config.Learning.HistoryDays);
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

    // The anchor is refused before any key is looked at (DECISIONS YAML-1).
    [Fact]
    public void FR19_ForbiddenKeyBehindAnAlias_IsRejected()
    {
        var result = Load("version: 1\nlearning: &settings\n  auto: true\nchecks: { <<: *settings, command: x }\n");

        AssertConfigError(result);
        Assert.Contains("line 2, column 11: an anchor is not allowed", result.Error.Message, StringComparison.Ordinal);
    }

    // R-ERR-5: an error message never echoes a value, which could be a secret pasted into the wrong file.
    [Fact]
    public void FR19_RejectionMessage_DoesNotEchoTheValue()
    {
        var result = Load("version: 1\nlearning:\n  api_key: " + FakeSecret + "\n");

        AssertConfigError(result);
        Assert.DoesNotContain(FakeSecret, result.Error.Message, StringComparison.Ordinal);
    }

    // Only a key from a fixed list of known names is printed; any other forbidden key, which could be a pasted
    // secret, is pointed to by position only.
    [Theory]
    [InlineData("sk-ant-not-a-real-key-123")]
    [InlineData("sk_live_token_ABCDEFGH")]
    [InlineData("pre_commit_cmd")]
    public void FR19_ForbiddenKeyOutsideTheKnownNames_IsNotEchoed(string key)
    {
        var result = Load("version: 1\nlearning:\n  " + key + ": 1\n");

        AssertConfigError(result);
        Assert.DoesNotContain(key, result.Error.Message, StringComparison.Ordinal);
        Assert.Contains("line 3, column 3", result.Error.Message, StringComparison.Ordinal);
        Assert.Contains("user config", result.Error.Message, StringComparison.Ordinal);
    }

    // A hostile repository must not be able to crash Tenet (and so break every commit) with deep nesting: this
    // input overflows the stack inside YamlDotNet's YamlStream.Load, so the depth guard must reject it first.
    [Theory]
    [InlineData('[', ']')]
    [InlineData('{', '}')]
    public void FR19_DeeplyNestedConfig_IsAConfigError(char open, char close)
    {
        var nested = open == '{'
            ? string.Concat(Enumerable.Repeat("{a: ", 8000)) + "1" + new string(close, 8000)
            : new string(open, 8000) + new string(close, 8000);

        var result = Load("version: 1\nlearning: " + nested + "\n");

        AssertConfigError(result);
        Assert.Contains("nested more than 32 levels", result.Error.Message, StringComparison.Ordinal);
    }

    // GHSA-r5w3-c3gf-w53h: a node that holds itself, used as a key, overflowed the stack inside YamlStream.Load of
    // YamlDotNet before 18.1.2, which kills the process. The other forms hold themselves in a value.
    [Theory]
    [InlineData("? &a [*a]\n: x\n")]
    [InlineData("? &a {*a : x}\n: x\n")]
    [InlineData("? &a {b: *a}\n: x\n")]
    [InlineData("learning: &a [*a]\n")]
    [InlineData("learning: &a {auto: *a}\n")]
    [InlineData("learning: &a {? *a : x}\n")]
    public void FR19_ConfigNodeThatHoldsItself_IsAConfigError(string yaml) => AssertConfigError(Load("version: 1\n" + yaml));

    // DECISIONS YAML-1: 40 aliases that each double the one before, used as a key, take 2^40 steps to hash inside
    // YamlStream.Load. The load runs beside a time limit, so a regression fails instead of never ending.
    [Fact]
    public async Task FR19_AliasBombUsedAsAKey_IsRefusedAtOnce()
    {
        var bomb = "version: 1\nz0: &z0 [x]\n"
            + string.Concat(Enumerable.Range(1, 40).Select(n => $"z{n}: &z{n} [*z{n - 1},*z{n - 1}]\n"))
            + "? *z40\n: x\n";

        var load = Task.Run(() => Load(bomb), TestContext.Current.CancellationToken);
        var finished = await Task.WhenAny(load, Task.Delay(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));

        Assert.Same(load, finished);
        var result = await load;
        AssertConfigError(result);
        Assert.Contains("line 2, column 5: an anchor is not allowed", result.Error.Message, StringComparison.Ordinal);
    }

    // DECISIONS YAML-1. The first case, an alias to the root, was an InvalidCastException from the deserializer.
    [Theory]
    [InlineData("&secret\nversion: 1\nlearning: *secret\n", "line 1, column 1: an anchor is not allowed")]
    [InlineData("version: 1\nlearning: &secret\n  auto: true\n", "line 2, column 11: an anchor is not allowed")]
    [InlineData("version: 1\nlearning:\n  auto: &secret true\n", "line 3, column 9: an anchor is not allowed")]
    [InlineData("version: 1\nlearning:\n  &secret auto: true\n", "line 3, column 3: an anchor is not allowed")]
    [InlineData("version: 1\nredaction:\n  extra_patterns: &secret [abc]\n", "line 3, column 19: an anchor is not allowed")]
    [InlineData("version: 1\nlearning: *secret\n", "line 2, column 11: an alias is not allowed")]
    public void FR19_AnchorOrAlias_IsAConfigError_AtItsPosition_WithoutItsName(string yaml, string problem)
    {
        var result = Load(yaml);

        AssertConfigError(result);
        Assert.Contains(problem, result.Error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("secret", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void QuotedTextThatLooksLikeAnAnchorOrAlias_IsPlainText()
    {
        var result = Load("version: 1 # &x *x\nredaction:\n  extra_patterns: ['&x', \"&y\", 'a&b*c']\n");

        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.Message);
        Assert.Equal(3, result.Value.Redaction.ExtraPatterns.Count());
    }

    // The root mapping is level 1, so 31 more sequences reach the limit of 32 exactly. Both inputs are still config
    // errors (a list is not a section); only the second is stopped by the depth guard.
    [Theory]
    [InlineData(31, false)]
    [InlineData(32, true)]
    public void DepthGuard_RejectsOnlyBeyondTheLimit(int sequences, bool rejectedForDepth)
    {
        var result = Load("version: 1\nlearning: " + new string('[', sequences) + new string(']', sequences) + "\n");

        AssertConfigError(result);
        Assert.Equal(rejectedForDepth, result.Error.Message.Contains("nested", StringComparison.Ordinal));
    }

    [Fact]
    public void FR19_OversizedConfig_IsAConfigError()
    {
        var result = Load(PaddedTo(64 * 1024 + 1));

        AssertConfigError(result);
        Assert.Contains("larger than 65536 bytes", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ConfigOfExactlyTheSizeLimit_IsRead()
    {
        Assert.True(Load(PaddedTo(64 * 1024)).IsSuccess);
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

    // Provisional limits (pending the owner's approval), one place in the code: ConfigLimits.
    [Theory]
    [InlineData("learning", "cluster_threshold", 2, 100)]
    [InlineData("learning", "backtest_commits", 1, 10000)]
    [InlineData("learning", "max_generation_attempts", 1, 10)]
    [InlineData("learning", "max_correction_lines", 1, 1000)]
    [InlineData("learning", "history_days", 1, 365)]
    [InlineData("rules", "health_window_days", 1, 365)]
    [InlineData("rules", "health_min_sample", 1, 10000)]
    [InlineData("checks", "timeout_ms", 100, 2000)]
    public void IntegerLimits_AreInclusive(string section, string key, int min, int max)
    {
        string Yaml(int value) => $"version: 1\n{section}:\n  {key}: {value}\n";

        Assert.True(Load(Yaml(min)).IsSuccess);
        Assert.True(Load(Yaml(max)).IsSuccess);
        AssertConfigError(Load(Yaml(min - 1)));
        AssertConfigError(Load(Yaml(max + 1)));
    }

    [Theory]
    [InlineData("0", true)]
    [InlineData("1", true)]
    [InlineData("-0.1", false)]
    [InlineData("1.5", false)]
    [InlineData(".nan", false)]
    [InlineData(".inf", false)]
    [InlineData("-.inf", false)]
    public void MaxFalseAlarmRate_IsAFiniteNumberFromZeroToOne(string value, bool valid)
    {
        var result = Load("version: 1\nrules:\n  max_false_alarm_rate: " + value + "\n");

        Assert.Equal(valid, result.IsSuccess);
    }

    // Extra patterns come from an untrusted repository and run over transcripts, so each must compile in linear-time
    // (non-backtracking) mode, must not match empty text, and must stay within the caps.
    [Theory]
    [InlineData("(unclosed")]
    [InlineData("(a)\\1")]
    [InlineData("a(?=b)")]
    [InlineData("(?<!a)b")]
    [InlineData("a*")]
    [InlineData("")]
    [InlineData("\\b")]
    [InlineData("\\B")]
    [InlineData("(?m)$")]
    [InlineData("x?")]
    [InlineData("a{1001}")]
    [InlineData("a{2147483647}")]
    [InlineData("a{99999999999}")]
    [InlineData("a{1,1001}")]
    [InlineData("a{5000,}")]
    [InlineData("(a{1000}){1000}")]
    public void ExtraPattern_ThatIsInvalidOrUnsafe_IsAConfigError_WithoutEchoingIt(string pattern)
    {
        var result = Load("version: 1\nredaction:\n  extra_patterns: ['" + pattern + "']\n");

        AssertConfigError(result);
        Assert.Contains("redaction.extra_patterns", result.Error.Message, StringComparison.Ordinal);
        if (pattern.Length > 0)
        {
            Assert.DoesNotContain(pattern, result.Error.Message, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("a{1000}")]
    [InlineData("a{2,1000}")]
    [InlineData("a{3,}")]
    [InlineData("\\bacme_[a-z]+\\b")]
    [InlineData("\\{literal\\}")]
    public void ExtraPattern_WithinTheLimits_IsAccepted(string pattern)
    {
        Assert.True(Load("version: 1\nredaction:\n  extra_patterns: ['" + pattern + "']\n").IsSuccess);
    }

    [Theory]
    [InlineData(100, 1, true)]
    [InlineData(101, 1, false)]
    [InlineData(1, 1000, true)]
    [InlineData(1, 1001, false)]
    public void ExtraPatterns_AreCappedInCountAndLength(int count, int length, bool valid)
    {
        var pattern = new string('a', length);
        var list = string.Join(", ", Enumerable.Repeat("'" + pattern + "'", count));

        var result = Load("version: 1\nredaction:\n  extra_patterns: [" + list + "]\n");

        Assert.Equal(valid, result.IsSuccess);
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

    // A valid config padded with a comment to exactly the given number of bytes (ASCII, so one byte per char).
    internal static string PaddedTo(int bytes)
    {
        const string Head = "version: 1\n#";
        return Head + new string('x', bytes - Head.Length - 1) + "\n";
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
