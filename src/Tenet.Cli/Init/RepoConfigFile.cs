using Tenet.Core.Init;

namespace Tenet.Cli.Init;

/// <summary>
/// Creates <c>.tenet/</c> and the repo config <c>.tenet/config.yml</c> with the defaults of SPEC.md §5.2 when there is
/// none; an existing config is kept as it is. Every key written here is one the repo config loader accepts.
/// </summary>
internal sealed class RepoConfigFile(GuardedFiles files)
{
    private const string Label = ".tenet/config.yml";
    private const int MaxBytes = 64 * 1024;

    private const string Template =
        """
        version: 1
        learning:
          auto: true                 # start `tenet learn --detach` after Stop and post-commit
          cluster_threshold: 3       # independent corrections needed
          backtest_commits: 200
          max_generation_attempts: 3
          max_correction_lines: 40   # larger hunks are rewrites, not rule-sized corrections
        rules:
          initial_mode: warn         # mode of a newly approved rule: shadow | warn | block
          health_window_days: 30
          health_min_sample: 10
          max_false_alarm_rate: 0.10
        checks:
          timeout_ms: 2000
          changed_lines_only: true
        hooks:
          claude_code: true
          cursor: true
          pre_commit: true
          post_commit: true
          bypass_guard: true         # deny agent commits that skip hooks
        handoff:
          commit: false              # false = HANDOFF.md is git-ignored
        redaction:
          extra_patterns: []         # extra regexes, added to the built-in set

        """;

    /// <summary>Creates the config in <paramref name="repositoryRoot"/> when missing; reports what it did.</summary>
    public InitMessage Ensure(string repositoryRoot)
    {
        var path = Path.Combine(repositoryRoot, ".tenet", "config.yml");
        // The 64 KiB of SPEC.md §5.2, enforced while reading (§7.11, R-SEC-16): no config needs more.
        var read = files.ReadText(repositoryRoot, path, MaxBytes);
        if (!read.IsSuccess)
        {
            return new InitMessage(InitOutcome.Refused, read.Error.Message);
        }

        if (read.Value is not null)
        {
            return new InitMessage(InitOutcome.Unchanged, $"Kept {Label}.");
        }

        var written = files.WriteText(repositoryRoot, path, Template.Replace("\r\n", "\n", StringComparison.Ordinal), executable: false);
        return written.IsSuccess
            ? new InitMessage(InitOutcome.Changed, $"Created {Label} with the default settings.")
            : new InitMessage(InitOutcome.Refused, written.Error.Message);
    }
}
