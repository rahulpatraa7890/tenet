using Tenet.Capture.Ingest;
using Tenet.Core.Domain;
using Tenet.Core.Hooks;
using Tenet.Core.Profiles;
using Tenet.Core.Redaction;
using Tenet.Core.Results;
using Tenet.Core.Storage;
using Tenet.Core.Time;
using Tenet.Profiles.Models;

namespace Tenet.Hooks.Capture;

/// <summary>
/// The capture every AI tool hook call does for its session (SPEC.md §3.1, §7.1, §7.9): registers the session on its
/// first call, ingests the transcript's new lines, resolves the session's current model and stores it, and marks the
/// session ended at Stop or active at any other event (Claude Code fires Stop at the end of every turn).
/// </summary>
public sealed class AgentSessionCapture
{
    private readonly string repoRoot;
    private readonly ISessionStore sessions;
    private readonly TranscriptIngest ingest;
    private readonly SessionModelResolver models;
    private readonly IRedactor redactor;
    private readonly IClock clock;

    /// <summary>Creates the capture for sessions working in the repository at <paramref name="repoRoot"/>.</summary>
    public AgentSessionCapture(
        string repoRoot,
        ISessionStore sessions,
        TranscriptIngest ingest,
        SessionModelResolver models,
        IRedactor redactor,
        IClock clock)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repoRoot);
        ArgumentNullException.ThrowIfNull(sessions);
        ArgumentNullException.ThrowIfNull(ingest);
        ArgumentNullException.ThrowIfNull(models);
        ArgumentNullException.ThrowIfNull(redactor);
        ArgumentNullException.ThrowIfNull(clock);
        this.repoRoot = repoRoot;
        this.sessions = sessions;
        this.ingest = ingest;
        this.models = models;
        this.redactor = redactor;
        this.clock = clock;
    }

    /// <summary>The <see cref="HookWork"/> of an AI tool event: captures the session and reports nothing to the model.</summary>
    public async Task<Result<HookResponse>> RunAsync(HookRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request is not AgentHookRequest agent)
        {
            return Result<HookResponse>.Success(HookResponse.Nothing);
        }

        var captured = await CaptureAsync(agent, cancellationToken).ConfigureAwait(false);
        return captured.IsSuccess
            ? Result<HookResponse>.Success(HookResponse.Nothing)
            : Result<HookResponse>.Failure(captured.Error);
    }

    /// <summary>Captures the session of <paramref name="request"/>. Fails with DatabaseBusy or KeyFormatInvalid.</summary>
    public async Task<Result> CaptureAsync(AgentHookRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var now = clock.UtcNow;

        // The first call of a session registers it (normally session-start; Tenet may be set up mid-session). The
        // transcript path is kept only when fully qualified, because tenet sync reopens it (SPEC.md §6).
        var transcriptPath = request.TranscriptPath is { } path && Path.IsPathFullyQualified(path) ? path : null;
        var registered = await sessions.AddAsync(
            new NewSession(request.SessionId, request.Tool, redactor.Redact(request.Model ?? ModelName.Unknown), transcriptPath, now),
            cancellationToken).ConfigureAwait(false);
        if (!registered.IsSuccess)
        {
            return Result.Failure(registered.Error);
        }

        var stored = await sessions.GetAsync(request.SessionId, cancellationToken).ConfigureAwait(false);
        if (!stored.IsSuccess)
        {
            return Result.Failure(stored.Error);
        }

        var read = await ingest.IngestAsync(repoRoot, request.SessionId, cancellationToken).ConfigureAwait(false);
        if (!read.IsSuccess)
        {
            return Result.Failure(read.Error);
        }

        var model = Model(request, read.Value, stored.Value?.Model);
        var status = request.Event == HookEvent.Stop ? SessionStatus.Ended : SessionStatus.Active;
        if (stored.Value is { } session
            && (model is null || session.Model == model.Value)
            && session.Status == status
            && status == SessionStatus.Active)
        {
            return Result.Success();
        }

        var updated = await sessions.UpdateStateAsync(request.SessionId, model, status, now, cancellationToken).ConfigureAwait(false);
        return updated.IsSuccess ? Result.Success() : Result.Failure(updated.Error);
    }

    // SPEC.md §7.9. When another hook of this session stored these lines first, the stored model read before the ingest
    // may be stale: that hook stores the model its lines name. Only this call's own payload model is written then; null
    // keeps the stored model.
    private Redacted<string>? Model(AgentHookRequest request, IngestReport read, string? storedModel)
    {
        if (read.Outcome != IngestOutcome.AlreadyIngested)
        {
            return redactor.Redact(models.Resolve(new ModelResolutionInput(request.Event, request.Model, read.NewestModel, storedModel)));
        }

        var payloadModel = models.Resolve(new ModelResolutionInput(request.Event, request.Model, null, null));
        return payloadModel == ModelName.Unknown ? null : redactor.Redact(payloadModel);
    }
}
