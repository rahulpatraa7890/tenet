using System.Collections.Frozen;
using System.Text.RegularExpressions;
using Tenet.Core.Domain;
using Tenet.Core.Results;

namespace Tenet.Core.Config.Yaml;

/// <summary>Checks the values of a repo config document and turns it into the immutable <see cref="RepoConfig"/>.</summary>
internal static class RepoConfigMapper
{
    public const int SupportedVersion = 1;

    // SPEC.md §5.2: the mode of a newly approved rule is shadow, warn or block.
    private static readonly FrozenDictionary<string, RuleMode> InitialModes = new Dictionary<string, RuleMode>(StringComparer.Ordinal)
    {
        ["shadow"] = RuleMode.Shadow,
        ["warn"] = RuleMode.Warn,
        ["block"] = RuleMode.Block,
    }.ToFrozenDictionary(StringComparer.Ordinal);

    public static Result<RepoConfig> Map(RepoConfigDocument document, string label)
    {
        var learning = document.Learning ?? new LearningSection();
        var rules = document.Rules ?? new RulesSection();
        var checks = document.Checks ?? new ChecksSection();
        var hooks = document.Hooks ?? new HooksSection();
        var handoff = document.Handoff ?? new HandoffSection();
        var extraPatterns = document.Redaction?.ExtraPatterns ?? [];

        var problem =
            document.Version != SupportedVersion ? $"'version' must be {SupportedVersion}." :
            learning.ClusterThreshold < 1 ? "'learning.cluster_threshold' must be at least 1." :
            learning.BacktestCommits < 1 ? "'learning.backtest_commits' must be at least 1." :
            learning.MaxGenerationAttempts < 1 ? "'learning.max_generation_attempts' must be at least 1." :
            learning.MaxCorrectionLines < 1 ? "'learning.max_correction_lines' must be at least 1." :
            !InitialModes.ContainsKey(rules.InitialMode ?? "") ? "'rules.initial_mode' must be shadow, warn or block." :
            rules.HealthWindowDays < 1 ? "'rules.health_window_days' must be at least 1." :
            rules.HealthMinSample < 1 ? "'rules.health_min_sample' must be at least 1." :
            rules.MaxFalseAlarmRate is < 0 or > 1 ? "'rules.max_false_alarm_rate' must be between 0 and 1." :
            checks.TimeoutMs < 1 ? "'checks.timeout_ms' must be at least 1." :
            !extraPatterns.All(IsRegex) ? "every entry of 'redaction.extra_patterns' must be a valid regular expression." :
            null;

        if (problem is not null)
        {
            return Result<RepoConfig>.Failure(ConfigYamlFile.Invalid(label, problem));
        }

        return Result<RepoConfig>.Success(new RepoConfig(
            new LearningConfig(
                learning.Auto,
                learning.ClusterThreshold,
                learning.BacktestCommits,
                learning.MaxGenerationAttempts,
                learning.MaxCorrectionLines),
            new RulesConfig(InitialModes[rules.InitialMode!], rules.HealthWindowDays, rules.HealthMinSample, rules.MaxFalseAlarmRate),
            new ChecksConfig(checks.TimeoutMs, checks.ChangedLinesOnly),
            new HooksConfig(hooks.ClaudeCode, hooks.Cursor, hooks.PreCommit, hooks.PostCommit, hooks.BypassGuard),
            new HandoffConfig(handoff.Commit),
            new RedactionConfig([.. extraPatterns.Select(pattern => pattern!)])));
    }

    private static bool IsRegex(string? pattern)
    {
        if (string.IsNullOrEmpty(pattern))
        {
            return false;
        }

        try
        {
            _ = new Regex(pattern, RegexOptions.None, TimeSpan.FromSeconds(1));
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }
}
