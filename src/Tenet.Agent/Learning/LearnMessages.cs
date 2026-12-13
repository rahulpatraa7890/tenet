using System.Globalization;

namespace Tenet.Agent.Learning;

/// <summary>The lines <c>tenet learn</c> prints and logs (SPEC.md §9 "Run order and output", §9.1 item 3; DECISIONS P2-32 (b), (d)).</summary>
public static class LearnMessages
{
    /// <summary>The line when <c>llm.provider</c> is <c>none</c>.</summary>
    public const string LearningOff = "tenet: learning is off (llm.provider: none in your user config).";

    /// <summary>The line when another run holds a live lease.</summary>
    public const string AlreadyRunning = "tenet: learn is already running in this repository.";

    /// <summary>The line of <c>tenet learn --detach</c> once the background run has started.</summary>
    public const string StartedInBackground = "tenet: learn started in the background; see .tenet/logs/.";

    /// <summary>What a run that was not stopped found and clustered.</summary>
    public static string Summary(LearnRun run)
    {
        ArgumentNullException.ThrowIfNull(run);
        return string.Create(
            CultureInfo.InvariantCulture,
            $"tenet: learn: {run.SilentFound} silent and {run.ChatFound} chat correction(s) found; {run.Clustered} clustered, {run.Proposed} cluster(s) proposed.");
    }

    /// <summary>
    /// What rule generation did, printed after the summary of a run that was not stopped (SPEC.md §9 "Rule generation in
    /// learn"; DECISIONS P3-7 (e)).
    /// </summary>
    public static string Candidates(LearnRun run)
    {
        ArgumentNullException.ThrowIfNull(run);
        return string.Create(
            CultureInfo.InvariantCulture,
            $"tenet: learn: {run.CandidatesProposed} candidate(s) proposed, {run.NotExpressible} cluster(s) closed as not expressible.");
    }

    /// <summary>The line on stderr when corrections were refused (the run exits 1).</summary>
    public static string Refused(int refused) => string.Create(
        CultureInfo.InvariantCulture,
        $"tenet: learn failed: {refused} correction(s) could not be clustered (invalid model output); they are tried again next run.");

    /// <summary>The cost line, the last line of every run that took the lease.</summary>
    public static string CostLine(LlmUsageTotals usage)
    {
        ArgumentNullException.ThrowIfNull(usage);
        var tokens = usage.Tokens;
        return string.Create(
            CultureInfo.InvariantCulture,
            $"tenet: LLM usage: {usage.CallsMade} call(s) made, {usage.FromCache} answered from the cache; tokens: {tokens.Input} input, {tokens.CacheRead} cache read, {tokens.CacheWrite} cache write, {tokens.Output} output.");
    }
}
