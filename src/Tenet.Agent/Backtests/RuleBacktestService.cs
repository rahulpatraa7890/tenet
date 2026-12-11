using Tenet.Core.Backtests;
using Tenet.Core.Checks;
using Tenet.Core.Results;

namespace Tenet.Agent.Backtests;

/// <summary>
/// <c>tenet backtest &lt;rule-id&gt;</c> (SPEC.md §2, §7.6; DECISIONS P3-6 (k), (l)): loads the rule files and backtests the
/// approved rule with that id. It writes nothing: the rule file's <c>backtest</c> numbers are not rewritten. An id that no
/// rule has is <see cref="ErrorCode.FileNotFound"/>; a rule file, or the rules folder, that does not load is
/// <see cref="ErrorCode.ConfigInvalid"/> with its reason; a backtest failure is returned as it is.
/// </summary>
public sealed class RuleBacktestService
{
    private readonly IRuleFileStore rules;
    private readonly IBacktester backtester;

    public RuleBacktestService(IRuleFileStore rules, IBacktester backtester)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(backtester);
        this.rules = rules;
        this.backtester = backtester;
    }

    /// <summary>The evidence of the rule <paramref name="ruleId"/>.</summary>
    public async Task<Result<BacktestEvidence>> RunAsync(string ruleId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ruleId);
        if (!RuleId.IsValid(ruleId))
        {
            return Unknown();
        }

        var loaded = await rules.LoadAllAsync(cancellationToken).ConfigureAwait(false);
        if (!loaded.IsSuccess)
        {
            return Result<BacktestEvidence>.Failure(new Error(ErrorCode.ConfigInvalid, loaded.Error.Message));
        }

        if (loaded.Value.Rules.FirstOrDefault(rule => string.Equals(rule.Id, ruleId, StringComparison.Ordinal)) is { } found)
        {
            return await backtester.RunAsync(found.Check, cancellationToken).ConfigureAwait(false);
        }

        // Every error about a rule file starts with its repo-relative path (SPEC.md §5.3).
        var prefix = $".tenet/rules/{ruleId}.yml:";
        return loaded.Value.Failures.FirstOrDefault(failure => failure.Message.StartsWith(prefix, StringComparison.Ordinal)) is { } notLoaded
            ? Result<BacktestEvidence>.Failure(new Error(ErrorCode.ConfigInvalid, notLoaded.Message))
            : Unknown();
    }

    private static Result<BacktestEvidence> Unknown() =>
        Result<BacktestEvidence>.Failure(new Error(ErrorCode.FileNotFound, "no approved rule has this id (.tenet/rules/<id>.yml)."));
}
