using Tenet.Core.Checks;
using Tenet.Core.Domain;
using Tenet.Core.Results;
using Tenet.Hooks.Checks;

namespace Tenet.Hooks.Tests.Checks;

/// <summary>
/// Rule health as the last step of a hook call (SPEC.md §3.3, §7.12; DECISIONS W4-f T4.6-2, T4.10-1): only for the rules
/// the run touched, from the modes their rule files set, and only when at least 200 ms of work time remain; a skip, a
/// failure or an overrun is only logged, and each demotion applied is logged.
/// </summary>
public sealed class RuleHealthStepTests
{
    private static readonly Dictionary<string, RuleMode> Touched = new(StringComparer.Ordinal) { ["no-db"] = RuleMode.Block };

    private readonly FakeRuleHealth health = new();
    private readonly RecordingLogger logger = new();
    private TimeSpan left = TimeSpan.FromSeconds(1);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task FR17_TheTouchedRules_AreEvaluated_FromTheirFileModes_AndADemotionIsLogged()
    {
        health.Demotions.Add(new RuleDemotionNotice("no-db", RuleMode.Warn, 3, 5));

        var demotions = await Step().EvaluateAsync(Touched, Token);

        Assert.Equal([new RuleDemotionNotice("no-db", RuleMode.Warn, 3, 5)], demotions);
        Assert.Equal(Touched, Assert.Single(health.Calls));
        Assert.Contains(logger.Entries, entry => entry.Message.Contains("tenet: rule no-db demoted locally to warn (false alarms 3/5); see tenet review", StringComparison.Ordinal));
    }

    // SPEC.md §3.3: health starts only when at least 200 ms remain before the stop point; a skip is only logged.
    [Theory]
    [InlineData(199, false)]
    [InlineData(200, true)]
    public async Task FR17_Health_StartsOnlyWithAtLeast200MsLeft(int leftMs, bool evaluated)
    {
        left = TimeSpan.FromMilliseconds(leftMs);

        var demotions = await Step().EvaluateAsync(Touched, Token);

        Assert.Empty(demotions);
        Assert.Equal(evaluated, health.Calls.Count == 1);
        Assert.Equal(!evaluated, logger.Entries.Count > 0);
    }

    [Fact]
    public async Task FR17_NoTouchedRule_EvaluatesNothing()
    {
        var demotions = await Step().EvaluateAsync(new Dictionary<string, RuleMode>(StringComparer.Ordinal), Token);

        Assert.Empty(demotions);
        Assert.Empty(health.Calls);
        Assert.Empty(logger.Entries);
    }

    // The check's result stands whatever happens here.
    [Fact]
    public async Task FR17_AHealthFailure_IsOnlyLogged()
    {
        health.Error = new Error(ErrorCode.DatabaseBusy, "the database is busy");

        var demotions = await Step().EvaluateAsync(Touched, Token);

        Assert.Empty(demotions);
        Assert.Contains(logger.Entries, entry => entry.Message.Contains("the database is busy", StringComparison.Ordinal));
    }

    // A health evaluation that runs past the stop point is stopped, so the hook's result still goes out.
    [Fact]
    public async Task FR17_AHealthEvaluationThatRunsTooLong_IsStopped_AndLogged()
    {
        left = TimeSpan.FromMilliseconds(300);
        health.Hang = true;

        var demotions = await Step().EvaluateAsync(Touched, Token);

        Assert.Empty(demotions);
        Assert.Contains(logger.Entries, entry => entry.Message.Contains("stopped", StringComparison.Ordinal));
    }

    private RuleHealthStep Step() => new(health, () => left, logger);
}

/// <summary>Rule health that records each evaluation and answers with <see cref="Demotions"/> or <see cref="Error"/>.</summary>
internal sealed class FakeRuleHealth : IRuleHealthService
{
    public List<IReadOnlyDictionary<string, RuleMode>> Calls { get; } = [];

    public List<RuleDemotionNotice> Demotions { get; } = [];

    public Error? Error { get; set; }

    public bool Hang { get; set; }

    public async Task<Result<IReadOnlyList<RuleDemotionNotice>>> EvaluateAsync(
        IReadOnlyDictionary<string, RuleMode> fileModes, CancellationToken cancellationToken)
    {
        Calls.Add(fileModes);
        if (Hang)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
        }

        return Error is { } error
            ? Result<IReadOnlyList<RuleDemotionNotice>>.Failure(error)
            : Result<IReadOnlyList<RuleDemotionNotice>>.Success(Demotions);
    }

    public Task<Result<IReadOnlyList<RuleHealthReport>>> ListAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
}
