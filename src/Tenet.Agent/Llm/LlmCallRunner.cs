using System.ClientModel;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.AI;
using Tenet.Core.Redaction;
using Tenet.Core.Results;
using Tenet.Core.Storage;
using Tenet.Core.Time;

namespace Tenet.Agent.Llm;

/// <summary>
/// Runs one LLM call (SPEC.md §9.1; DECISIONS P2-19): cache lookup → budget → request → validate → store → usage row.
/// The request is the prompt file as the system message (the stable prefix) and the rendered data as the user
/// message; it offers no tools (R-SEC-13). A cache hit sends nothing and takes nothing from the budget. Invalid output
/// is retried at most twice (R-LLM-2). The reply is redacted before it is parsed, so the record returned and the
/// output stored are the same redacted text (R-SEC-1).
/// </summary>
public sealed class LlmCallRunner
{
    private readonly LlmClients clients;
    private readonly PromptLoader prompts;
    private readonly ILlmResultStore results;
    private readonly ILlmUsageStore usage;
    private readonly IRedactor redactor;
    private readonly IClock clock;

    /// <summary>Creates a runner for one <c>tenet learn</c> run.</summary>
    public LlmCallRunner(
        LlmClients clients, PromptLoader prompts, ILlmResultStore results, ILlmUsageStore usage, IRedactor redactor, IClock clock)
    {
        ArgumentNullException.ThrowIfNull(clients);
        ArgumentNullException.ThrowIfNull(prompts);
        ArgumentNullException.ThrowIfNull(results);
        ArgumentNullException.ThrowIfNull(usage);
        ArgumentNullException.ThrowIfNull(redactor);
        ArgumentNullException.ThrowIfNull(clock);

        this.clients = clients;
        this.prompts = prompts;
        this.results = results;
        this.usage = usage;
        this.redactor = redactor;
        this.clock = clock;
    }

    /// <summary>
    /// The validated output of <paramref name="call"/> for <paramref name="input"/>. Fails with LlmBudgetUsedUp (nothing
    /// sent), LlmRefused (invalid three times), Timeout, LlmRequestFailed, KeyFormatInvalid or DatabaseBusy.
    /// </summary>
    public async Task<Result<T>> RunAsync<T>(LlmCall<T> call, LlmInput input, CancellationToken cancellationToken)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(call);
        ArgumentNullException.ThrowIfNull(input);

        var prompt = prompts.Load(call.CallId);
        var tier = clients.For(call.Tier);
        var data = PromptRenderer.Render(input);
        var key = new LlmResultKey(call.CallId, prompt.Version, tier.Model, Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(data))));

        var cached = await results.GetAsync(key, cancellationToken).ConfigureAwait(false);
        if (!cached.IsSuccess)
        {
            return Result<T>.Failure(cached.Error);
        }

        if (cached.Value is { } stored && LlmOutputParser.Parse(stored, call) is { } hit)
        {
            var recorded = await RecordAsync(call, tier, LlmTokenCounts.None, 0, LlmCallOutcome.Valid, fromCache: true, cancellationToken).ConfigureAwait(false);
            return recorded.IsSuccess ? Result<T>.Success(hit) : Result<T>.Failure(recorded.Error);
        }

        if (cached.Value is not null)
        {
            // A stored output that no longer passes the call's validation is stale: removed, so the new one replaces it
            // (DECISIONS P2-27).
            var removed = await results.DeleteAsync(key, cancellationToken).ConfigureAwait(false);
            if (!removed.IsSuccess)
            {
                return Result<T>.Failure(removed.Error);
            }
        }

        ChatMessage[] messages = [new(ChatRole.System, prompt.Text), new(ChatRole.User, data)];
        var options = new ChatOptions
        {
            MaxOutputTokens = call.MaxOutputTokens,
            Reasoning = clients.SendsEffort && call.Effort is { } effort ? new ReasoningOptions { Effort = effort } : null,
        };

        for (var attempt = 0; attempt <= LlmLimits.MaxInvalidOutputRetries; attempt++)
        {
            var outcome = await AttemptAsync(call, tier, key, messages, options, cancellationToken).ConfigureAwait(false);
            if (outcome is not null)
            {
                return outcome;
            }
        }

        return Result<T>.Failure(new Error(
            ErrorCode.LlmRefused,
            FormattableString.Invariant($"The model's output for {call.CallId} failed validation {LlmLimits.MaxInvalidOutputRetries + 1} times (R-LLM-2).")));
    }

    // Null means "invalid output, try again"; anything else ends the call.
    private async Task<Result<T>?> AttemptAsync<T>(
        LlmCall<T> call, LlmTierClient tier, LlmResultKey key, ChatMessage[] messages, ChatOptions options, CancellationToken cancellationToken)
        where T : class
    {
        var started = Stopwatch.GetTimestamp();
        var sent = await SendAsync(tier.Client, messages, options, cancellationToken).ConfigureAwait(false);
        var latency = (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        if (sent.Failure is { Code: ErrorCode.LlmBudgetUsedUp } budgetUsedUp)
        {
            return Result<T>.Failure(budgetUsedUp);
        }

        var tokens = Tokens(sent.Response?.Usage);
        if (sent.Failure is { } failure)
        {
            var failed = await RecordAsync(call, tier, tokens, latency, sent.Outcome, fromCache: false, cancellationToken).ConfigureAwait(false);
            return Result<T>.Failure(failed.IsSuccess ? failure : failed.Error);
        }

        if (call.EmptyReplyFails && string.IsNullOrWhiteSpace(sent.Response?.Text))
        {
            var empty = await RecordAsync(call, tier, tokens, latency, LlmCallOutcome.Failed, fromCache: false, cancellationToken).ConfigureAwait(false);
            return Result<T>.Failure(empty.IsSuccess
                ? new Error(ErrorCode.LlmRequestFailed, $"The model sent an empty reply to {call.CallId}; check llm.provider and the endpoint.")
                : empty.Error);
        }

        var json = sent.Response is null ? null : redactor.Redact(LlmOutputParser.JsonText(sent.Response.Text));
        var output = json is null ? null : LlmOutputParser.Parse(json.Value, call);
        var recorded = await RecordAsync(
            call, tier, tokens, latency, output is null ? LlmCallOutcome.Invalid : LlmCallOutcome.Valid, fromCache: false, cancellationToken)
            .ConfigureAwait(false);
        if (!recorded.IsSuccess)
        {
            return Result<T>.Failure(recorded.Error);
        }

        if (output is null)
        {
            return null;
        }

        var stored = await results.AddAsync(new NewLlmResult(key, json!, clock.UtcNow), cancellationToken).ConfigureAwait(false);
        return stored.IsSuccess ? Result<T>.Success(output) : Result<T>.Failure(stored.Error);
    }

    // The failures of the IChatClient pipeline arrive as exceptions; each expected one becomes an outcome (R-PAT-9).
    private static async Task<(ChatResponse? Response, LlmCallOutcome Outcome, Error? Failure)> SendAsync(
        IChatClient client, ChatMessage[] messages, ChatOptions options, CancellationToken cancellationToken)
    {
        try
        {
            return (await client.GetResponseAsync(messages, options, cancellationToken).ConfigureAwait(false), LlmCallOutcome.Valid, null);
        }
        catch (LlmBudgetExhaustedException exception)
        {
            return (null, LlmCallOutcome.Failed, new Error(ErrorCode.LlmBudgetUsedUp, exception.Message));
        }
        // An over-limit body, or a 200 that is not JSON (a proxy's HTML page) is an invalid output (DECISIONS P2-27).
        catch (Exception exception) when (exception is LlmResponseTooLargeException or JsonException)
        {
            return (null, LlmCallOutcome.Invalid, null);
        }
        catch (Exception exception) when (exception is OperationCanceledException or TimeoutException && !cancellationToken.IsCancellationRequested)
        {
            return (null, LlmCallOutcome.Timeout, new Error(ErrorCode.Timeout, "The LLM call ran past its time limit (R-PERF-4)."));
        }
        // A body cut short arrives as an IOException (HttpIOException): a failed call, like an HTTP error.
        catch (Exception exception) when (exception is LlmHttpException or ClientResultException or HttpRequestException or IOException)
        {
            var status = LlmFailure.Status(exception) is { } code ? FormattableString.Invariant($" (HTTP {code})") : string.Empty;
            return (null, LlmCallOutcome.Failed, new Error(ErrorCode.LlmRequestFailed, $"The LLM request failed{status}."));
        }
    }

    private Task<Result<bool>> RecordAsync<T>(
        LlmCall<T> call, LlmTierClient tier, LlmTokenCounts tokens, long latencyMs, LlmCallOutcome outcome, bool fromCache, CancellationToken cancellationToken)
        where T : class =>
        usage.AddAsync(new NewLlmUsage(call.CallId, tier.Model, tokens, latencyMs, outcome, fromCache, clock.UtcNow), cancellationToken);

    private static LlmTokenCounts Tokens(UsageDetails? details) => details is null
        ? LlmTokenCounts.None
        : new LlmTokenCounts(
            details.InputTokenCount ?? 0,
            details.CachedInputTokenCount ?? 0,
            details.AdditionalCounts?.GetValueOrDefault(LlmUsageKeys.CacheWriteInputTokens) ?? 0,
            details.OutputTokenCount ?? 0);
}
