using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging;
using Tenet.Agent.Llm;
using Tenet.Core.Checks;
using Tenet.Core.Domain;
using Tenet.Core.Generation;
using Tenet.Core.Redaction;
using Tenet.Core.Results;
using Tenet.Core.Storage;

namespace Tenet.Agent.Generation;

/// <summary>
/// Generates the rule of one proposed cluster (SPEC.md §7.5, §7.19, §9; FR-7, FR-24; DECISIONS P3-5): C3 infers the rule
/// once, then each attempt asks C4 for the check, and optionally a fix, and runs the validation ladder and, for a fix,
/// the fix validation, sending the last failure back, at most <c>learning.max_generation_attempts</c> times. A rule that
/// passes with a valid fix, or with none offered, ends generation. A rule that passes while its fix fails is kept as the
/// fallback and the fix is retried; after the last attempt the latest such rule is returned without its fix, with the
/// reason recorded (§7.19 step 2). With no rule that passed, after the last failed attempt, or when C3's output is
/// refused, the cluster closes as <c>not_expressible</c>. A failure that is not the rule's (budget, an LLM request that
/// fails or gets an empty reply, database, check engine, the conflict check) stops generation and leaves the cluster
/// proposed, as does a cluster with no invalid example to check a rule against, which sends nothing (DECISIONS P3-5 g,
/// h). It stores no candidate and never approves a rule (AGENTS.md rule 12).
/// </summary>
public sealed partial class LlmRuleGenerator : IRuleGenerator
{
    private const string C3Refused = "the model's C3 output failed validation three times";

    private const string FixChangedByRedaction =
        "The fix changes under secret redaction, so it cannot be stored as validated; do not write anything that looks like a secret into the fix.";

    private readonly ICorrectionStore corrections;
    private readonly IClusterStore clusters;
    private readonly LlmCallRunner runner;
    private readonly RuleValidationLadder ladder;
    private readonly FixValidator fixValidator;
    private readonly ICandidateRuleParser parser;
    private readonly IRedactor redactor;
    private readonly ILogger<LlmRuleGenerator> logger;
    private readonly int maxGenerationAttempts;
    private readonly int maxCorrectionLines;

    /// <summary>
    /// Creates a generator; <paramref name="maxGenerationAttempts"/> and <paramref name="maxCorrectionLines"/> are the repo
    /// config's <c>learning.max_generation_attempts</c> and <c>learning.max_correction_lines</c>.
    /// </summary>
    public LlmRuleGenerator(
        ICorrectionStore corrections,
        IClusterStore clusters,
        LlmCallRunner runner,
        RuleValidationLadder ladder,
        FixValidator fixValidator,
        ICandidateRuleParser parser,
        IRedactor redactor,
        ILogger<LlmRuleGenerator> logger,
        int maxGenerationAttempts,
        int maxCorrectionLines)
    {
        ArgumentNullException.ThrowIfNull(corrections);
        ArgumentNullException.ThrowIfNull(clusters);
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(ladder);
        ArgumentNullException.ThrowIfNull(fixValidator);
        ArgumentNullException.ThrowIfNull(parser);
        ArgumentNullException.ThrowIfNull(redactor);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxGenerationAttempts, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxCorrectionLines, 1);

        this.corrections = corrections;
        this.clusters = clusters;
        this.runner = runner;
        this.ladder = ladder;
        this.fixValidator = fixValidator;
        this.parser = parser;
        this.redactor = redactor;
        this.logger = logger;
        this.maxGenerationAttempts = maxGenerationAttempts;
        this.maxCorrectionLines = maxCorrectionLines;
    }

    /// <inheritdoc />
    public async Task<Result<RuleGeneration>> GenerateAsync(long clusterId, CancellationToken cancellationToken)
    {
        var found = await clusters.GetAsync(clusterId, cancellationToken).ConfigureAwait(false);
        if (!found.IsSuccess)
        {
            return Result<RuleGeneration>.Failure(found.Error);
        }

        if (found.Value is not { Status: ClusterStatus.Proposed } cluster)
        {
            return Result<RuleGeneration>.Failure(new Error(
                ErrorCode.TransitionNotAllowed,
                FormattableString.Invariant($"Cluster {clusterId} is not a proposed cluster; no rule is generated for it (SPEC.md §7.5).")));
        }

        var listed = await corrections.ListByClusterAsync(clusterId, cancellationToken).ConfigureAwait(false);
        if (!listed.IsSuccess)
        {
            return Result<RuleGeneration>.Failure(listed.Error);
        }

        var examples = Examples(clusterId, listed.Value);
        if (!examples.Rule.Any(example => example.MustHit))
        {
            return Result<RuleGeneration>.Failure(new Error(
                ErrorCode.NoInvalidExample,
                FormattableString.Invariant($"Cluster {clusterId} has no invalid example a rule can be checked against; no rule is generated for it and it stays proposed (DECISIONS P3-5 h).")));
        }

        var clusterSections = RuleGenerationInput.Cluster(cluster, redactor);
        var correctionSections = RuleGenerationInput.Corrections(listed.Value, maxCorrectionLines, redactor);
        var inferred = await runner.RunAsync(
            C3Call.For(cluster.Language, parser, redactor), new LlmInput(clusterSections, correctionSections), cancellationToken)
            .ConfigureAwait(false);
        if (!inferred.IsSuccess)
        {
            return inferred.Error.Code == ErrorCode.LlmRefused
                ? await CloseAsync(clusterId, attempts: 0, C3Refused, cancellationToken).ConfigureAwait(false)
                : Result<RuleGeneration>.Failure(inferred.Error);
        }

        var fields = StoredFields.Of(inferred.Value, redactor);
        IReadOnlyList<PromptSection> stable = [.. clusterSections, .. correctionSections, .. RuleGenerationInput.Inferred(fields, redactor)];
        var written = await CheckAttempts.RunAsync(
            runner,
            ladder,
            redactor,
            maxGenerationAttempts,
            stable,
            fields,
            examples.Rule,
            (candidate, check, fix, token) => FixReasonAsync(candidate, check, fix, examples.Fix, token),
            cancellationToken)
            .ConfigureAwait(false);
        if (!written.IsSuccess)
        {
            return Result<RuleGeneration>.Failure(written.Error);
        }

        if (written.Value.Rule is not { } rule)
        {
            return await CloseAsync(clusterId, maxGenerationAttempts, written.Value.Reason, cancellationToken).ConfigureAwait(false);
        }

        if (rule.Candidate.FixRejectedReason is { } dropped)
        {
            FixDropped(logger, clusterId.ToString(CultureInfo.InvariantCulture), maxGenerationAttempts, dropped.Value);
        }

        return Result<RuleGeneration>.Success(new RuleGeneration(rule));
    }

    // SPEC.md §7.19 step 2: the stored fix is the validated one, so a fix that redaction would change is refused.
    private async Task<Result<string?>> FixReasonAsync(
        CandidateRuleText candidate, RuleCheck check, string fix, IReadOnlyList<FixExample> examples, CancellationToken cancellationToken) =>
        redactor.Redact(fix).Value != fix
            ? Result<string?>.Success(FixChangedByRedaction)
            : await fixValidator.ValidateAsync(candidate, check, examples, cancellationToken).ConfigureAwait(false);

    // SPEC.md §7.5: the invalid examples are every correction's before, the valid ones every after; an example over the
    // engine's snippet limit is left out, with a log line (DECISIONS P3-5 h). Only the first corrections are shown to the
    // model, so only their examples are named in a failure reason. The fix examples pair each before that is checked with
    // its correction's after (SPEC.md §7.19 step 2).
    private ClusterExamples Examples(long clusterId, IReadOnlyList<Correction> listed)
    {
        var examples = new List<RuleExample>();
        var fixExamples = new List<FixExample>();
        foreach (var (correction, index) in listed.Select((correction, index) => (correction, index)))
        {
            var shown = index < RuleGenerationInput.MaxCorrectionsSent;
            var before = new RuleExample(RuleGenerationInput.Label("before", index), correction.Before, MustHit: true, shown);
            var after = correction.After is { } text ? new RuleExample(RuleGenerationInput.Label("after", index), text, MustHit: false, shown) : null;
            if (Add(before))
            {
                fixExamples.Add(new FixExample(before, after));
            }

            if (after is not null)
            {
                Add(after);
            }
        }

        return new ClusterExamples(examples, fixExamples);

        bool Add(RuleExample example)
        {
            if (Encoding.UTF8.GetByteCount(example.Code) > ICheckEngine.MaxSnippetBytes)
            {
                ExampleTooLarge(logger, clusterId.ToString(CultureInfo.InvariantCulture), example.Label, ICheckEngine.MaxSnippetBytes);
                return false;
            }

            examples.Add(example);
            return true;
        }
    }

    // SPEC.md §7.5 step 4: no rule; the cluster closes through the store, which refuses a cluster that has a candidate.
    private async Task<Result<RuleGeneration>> CloseAsync(long clusterId, int attempts, string reason, CancellationToken cancellationToken)
    {
        var closed = await clusters.CloseNotExpressibleAsync(clusterId, cancellationToken).ConfigureAwait(false);
        if (!closed.IsSuccess)
        {
            return Result<RuleGeneration>.Failure(closed.Error);
        }

        if (!closed.Value)
        {
            return Result<RuleGeneration>.Failure(new Error(
                ErrorCode.TransitionNotAllowed,
                FormattableString.Invariant($"Cluster {clusterId} has a rule candidate; it is closed only when that candidate is decided (DECISIONS P3-4).")));
        }

        NotExpressible(logger, clusterId.ToString(CultureInfo.InvariantCulture), attempts, reason);
        return Result<RuleGeneration>.Success(RuleGeneration.NotExpressible);
    }

    [LoggerMessage(EventId = 100, Level = LogLevel.Information,
        Message = "Rule generation for cluster {ClusterId} found no rule after {Attempts} attempt(s); the cluster is closed as not_expressible. Last reason: {Reason}")]
    private static partial void NotExpressible(ILogger logger, string clusterId, int attempts, string reason);

    [LoggerMessage(EventId = 101, Level = LogLevel.Warning,
        Message = "Rule generation for cluster {ClusterId} left {Example} out of validation: it is larger than the check engine's {Limit}-byte snippet limit.")]
    private static partial void ExampleTooLarge(ILogger logger, string clusterId, string example, int limit);

    [LoggerMessage(EventId = 102, Level = LogLevel.Information,
        Message = "Rule generation for cluster {ClusterId} kept its rule without a fix after {Attempts} attempt(s). Reason: {Reason}")]
    private static partial void FixDropped(ILogger logger, string clusterId, int attempts, string reason);

    // The examples of one cluster: those the rule is validated on, and the before/after pairs its fix is validated on.
    private sealed record ClusterExamples(IReadOnlyList<RuleExample> Rule, IReadOnlyList<FixExample> Fix);
}
