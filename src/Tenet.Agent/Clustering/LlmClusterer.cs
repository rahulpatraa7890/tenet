using System.Globalization;
using Microsoft.Extensions.Logging;
using Tenet.Agent.Llm;
using Tenet.Core.Corrections;
using Tenet.Core.Domain;
using Tenet.Core.Redaction;
using Tenet.Core.Results;
using Tenet.Core.Storage;
using Tenet.Core.Time;

namespace Tenet.Agent.Clustering;

/// <summary>
/// Clusters corrections with call C2 (SPEC.md §7.4, §9; FR-6; DECISIONS P2-20, P2-31). The small model sees the
/// correction and the open and proposed clusters of its language, and answers with a statement and a cluster id or
/// "new". The store proposes a cluster when its independent size reaches <c>learning.cluster_threshold</c>; nothing here
/// moves a cluster further, approves a rule or raises a mode (AGENTS.md rule 12).
/// </summary>
public sealed partial class LlmClusterer : IClusterer
{
    // learning.cluster_threshold's minimum (SPEC.md §5.2): a new cluster of one is never proposed, so a lower threshold
    // would leave it open at the threshold.
    private const int MinClusterThreshold = 2;

    private readonly ICorrectionStore corrections;
    private readonly IClusterStore clusters;
    private readonly LlmCallRunner runner;
    private readonly IRedactor redactor;
    private readonly IClock clock;
    private readonly ILogger<LlmClusterer> logger;
    private readonly int clusterThreshold;
    private readonly int maxCorrectionLines;

    /// <summary>
    /// Creates a clusterer; <paramref name="clusterThreshold"/> and <paramref name="maxCorrectionLines"/> are the repo
    /// config's <c>learning.cluster_threshold</c> and <c>learning.max_correction_lines</c>.
    /// </summary>
    public LlmClusterer(
        ICorrectionStore corrections,
        IClusterStore clusters,
        LlmCallRunner runner,
        IRedactor redactor,
        IClock clock,
        ILogger<LlmClusterer> logger,
        int clusterThreshold,
        int maxCorrectionLines)
    {
        ArgumentNullException.ThrowIfNull(corrections);
        ArgumentNullException.ThrowIfNull(clusters);
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(redactor);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentOutOfRangeException.ThrowIfLessThan(clusterThreshold, MinClusterThreshold);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxCorrectionLines, 1);

        this.corrections = corrections;
        this.clusters = clusters;
        this.runner = runner;
        this.redactor = redactor;
        this.clock = clock;
        this.logger = logger;
        this.clusterThreshold = clusterThreshold;
        this.maxCorrectionLines = maxCorrectionLines;
    }

    /// <inheritdoc />
    public async Task<Result<ClusteringRun>> AssignUnclusteredAsync(CancellationToken cancellationToken)
    {
        var unclustered = await corrections.ListUnclusteredAsync(cancellationToken).ConfigureAwait(false);
        if (!unclustered.IsSuccess)
        {
            return Result<ClusteringRun>.Failure(unclustered.Error);
        }

        var run = new ClusteringRun(0, 0, 0, BudgetUsedUp: false);
        foreach (var correction in unclustered.Value)
        {
            var assigned = await AssignAsync(correction, cancellationToken).ConfigureAwait(false);
            if (assigned.IsSuccess)
            {
                run = run with
                {
                    Clustered = run.Clustered + (assigned.Value == ClusterJoin.NotJoined ? 0 : 1),
                    Proposed = run.Proposed + (assigned.Value == ClusterJoin.JoinedAndProposed ? 1 : 0),
                };
                continue;
            }

            switch (assigned.Error.Code)
            {
                // R-LLM-6: a clean stop; the rest waits for the next run.
                case ErrorCode.LlmBudgetUsedUp:
                    return Result<ClusteringRun>.Success(run with { BudgetUsedUp = true });

                // DECISIONS P2-31 (a): logged without its text; the correction stays unclustered for the next run.
                case ErrorCode.LlmRefused:
                    CorrectionRefused(logger, correction.Id.ToString(CultureInfo.InvariantCulture));
                    run = run with { Refused = run.Refused + 1 };
                    break;

                default:
                    return Result<ClusteringRun>.Failure(assigned.Error);
            }
        }

        return Result<ClusteringRun>.Success(run);
    }

    /// <inheritdoc />
    public async Task<Result<ClusterJoin>> AssignAsync(Correction correction, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(correction);

        var shown = await clusters.ListForClusteringAsync(redactor.Redact(correction.Language), cancellationToken).ConfigureAwait(false);
        if (!shown.IsSuccess)
        {
            return Result<ClusterJoin>.Failure(shown.Error);
        }

        var call = C2Call.For(shown.Value.Select(cluster => cluster.Id).ToHashSet(), redactor);
        var answer = await runner.RunAsync(call, Input(correction, shown.Value), cancellationToken).ConfigureAwait(false);
        if (!answer.IsSuccess)
        {
            return Result<ClusterJoin>.Failure(answer.Error);
        }

        var statement = C2Call.StoredStatement(answer.Value, redactor);
        if (answer.Value.ClusterId is { } clusterId)
        {
            // The store keeps a chat correction's own statement and gives a silent one C2's (ARCHITECTURE.md §5).
            return await clusters.AddCorrectionAsync(clusterId, correction.Id, statement, clusterThreshold, cancellationToken)
                .ConfigureAwait(false);
        }

        // DECISIONS P2-31 (c): a new cluster takes the correction's own statement (C1's for chat), else C2's.
        var own = correction.RuleStatement is { } stated ? redactor.Redact(stated) : statement;
        var started = await clusters.AddAsync(new NewCluster(own, clock.UtcNow), correction.Id, cancellationToken).ConfigureAwait(false);
        return started.IsSuccess
            ? Result<ClusterJoin>.Success(started.Value is null ? ClusterJoin.NotJoined : ClusterJoin.Joined)
            : Result<ClusterJoin>.Failure(started.Error);
    }

    // SPEC.md §7.4 and §9 (C2 row; DECISIONS P2-31 (b), (e)): the shown clusters as the stable part, then the chat
    // statement, before and after, each cut; no file path and no language. Stored text is redacted already; it is
    // redacted again here so only Redacted text can reach the request (R-SEC-1), and before and after are redacted
    // before they are cut, so a secret the stored text still holds is replaced whole even when it crosses the cut.
    private LlmInput Input(Correction correction, IReadOnlyList<Cluster> shown)
    {
        var listed = string.Join('\n', shown.Select(cluster =>
            cluster.Id.ToString(CultureInfo.InvariantCulture) + ": " + cluster.RuleStatement));
        var item = new List<PromptSection>();
        if (correction.Source == CorrectionSource.Chat && correction.RuleStatement is { } stated)
        {
            item.Add(Section("statement", stated));
        }

        item.Add(CutSection("before", correction.Before));
        if (correction.After is { } after)
        {
            item.Add(CutSection("after", after));
        }

        return new LlmInput([Section("clusters", listed)], item);
    }

    private PromptSection Section(string label, string text) => new(label, redactor.Redact(text));

    private PromptSection CutSection(string label, string text) =>
        Section(label, SnippetCut.Cut(redactor.Redact(text).Value, maxCorrectionLines));

    [LoggerMessage(EventId = 70, Level = LogLevel.Warning,
        Message = "Clustering skipped correction {CorrectionId}: the model's C2 output failed validation three times; it is tried again in the next run.")]
    private static partial void CorrectionRefused(ILogger logger, string correctionId);
}
