using System.Collections.Frozen;
using System.Text.RegularExpressions;
using Tenet.Core.Domain;
using Tenet.Core.Results;
using static Tenet.Core.Config.Yaml.ConfigLimits;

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
            OutOfRange("learning.cluster_threshold", learning.ClusterThreshold, MinClusterThreshold, MaxClusterThreshold) ??
            OutOfRange("learning.backtest_commits", learning.BacktestCommits, MinBacktestCommits, MaxBacktestCommits) ??
            OutOfRange("learning.max_generation_attempts", learning.MaxGenerationAttempts, MinGenerationAttempts, MaxGenerationAttempts) ??
            OutOfRange("learning.max_correction_lines", learning.MaxCorrectionLines, MinCorrectionLines, MaxCorrectionLines) ??
            (!InitialModes.ContainsKey(rules.InitialMode ?? "") ? "'rules.initial_mode' must be shadow, warn or block." : null) ??
            OutOfRange("rules.health_window_days", rules.HealthWindowDays, MinHealthWindowDays, MaxHealthWindowDays) ??
            OutOfRange("rules.health_min_sample", rules.HealthMinSample, MinHealthSample, MaxHealthSample) ??
            (!IsRate(rules.MaxFalseAlarmRate) ? "'rules.max_false_alarm_rate' must be a number from 0 to 1." : null) ??
            OutOfRange("checks.timeout_ms", checks.TimeoutMs, MinCheckTimeoutMs, MaxCheckTimeoutMs) ??
            ExtraPatternsProblem(extraPatterns);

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

    private static string? OutOfRange(string key, int value, int min, int max) =>
        value < min || value > max ? $"'{key}' must be from {min} to {max}." : null;

    private static bool IsRate(double rate) => double.IsFinite(rate) && rate is >= 0 and <= 1;

    // The patterns come from an untrusted repository and run over every transcript, so they are held to what the
    // redactor can run safely. The message names the entry by number, never by its text (R-ERR-5).
    private static string? ExtraPatternsProblem(List<string?> patterns)
    {
        if (patterns.Count > MaxExtraPatterns)
        {
            return $"'redaction.extra_patterns' may hold at most {MaxExtraPatterns} patterns.";
        }

        for (var index = 0; index < patterns.Count; index++)
        {
            if (!IsSafePattern(patterns[index]))
            {
                return $"entry {index + 1} of 'redaction.extra_patterns' must be a regular expression of at most "
                    + $"{MaxExtraPatternLength} characters that runs in non-backtracking mode (no backreferences or "
                    + "lookarounds) and does not match empty text.";
            }
        }

        return null;
    }

    private static bool IsSafePattern(string? pattern)
    {
        if (string.IsNullOrEmpty(pattern) || pattern.Length > MaxExtraPatternLength)
        {
            return false;
        }

        try
        {
            return !new Regex(pattern, RegexOptions.NonBacktracking | RegexOptions.CultureInvariant).IsMatch("");
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (NotSupportedException)
        {
            return false;
        }
    }
}
