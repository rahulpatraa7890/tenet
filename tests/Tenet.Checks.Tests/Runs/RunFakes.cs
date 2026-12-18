using Microsoft.Extensions.Logging;
using Tenet.Core.Checks;
using Tenet.Core.Domain;
using Tenet.Core.Profiles;
using Tenet.Core.Redaction;
using Tenet.Core.Results;
using Tenet.Core.Storage;
using Tenet.Core.Time;

namespace Tenet.Checks.Tests.Runs;

/// <summary>An engine that returns the hits it was given for the files it is asked about, and records each run.</summary>
internal sealed class FakeEngine : ICheckEngine
{
    public List<Hit> Hits { get; } = [];

    /// <summary>Hits returned whatever rules the run was given, as a misbehaving engine would.</summary>
    public List<Hit> UnrequestedHits { get; } = [];

    public Error? Failure { get; set; }

    public List<(IReadOnlyList<RuleCheck> Rules, IReadOnlyList<string> Files)> Runs { get; } = [];

    public string Name => "fake";

    public Task<Result> ValidateAsync(RuleCheck rule, CancellationToken cancellationToken) =>
        throw new NotSupportedException("the check runner does not validate");

    public Task<Result<IReadOnlyList<Hit>>> RunAsync(
        IReadOnlyList<RuleCheck> rules, string repoRoot, IReadOnlyList<string> repoRelativeFiles, CancellationToken cancellationToken)
    {
        Runs.Add((rules, repoRelativeFiles));
        if (Failure is { } failure)
        {
            return Task.FromResult(Result<IReadOnlyList<Hit>>.Failure(failure));
        }

        var ids = rules.Select(rule => rule.RuleId).ToHashSet(StringComparer.Ordinal);
        IReadOnlyList<Hit> hits = [.. Hits.Where(hit => ids.Contains(hit.RuleId) && repoRelativeFiles.Contains(hit.File)), .. UnrequestedHits];
        return Task.FromResult(Result<IReadOnlyList<Hit>>.Success(hits));
    }

    /// <summary>Hits of a snippet run, by the snippet's text; each comes back with an empty file, as the engine gives it.</summary>
    public Dictionary<string, List<Hit>> SnippetHits { get; } = new(StringComparer.Ordinal);

    public List<(IReadOnlyList<RuleCheck> Rules, string Snippet)> SnippetRuns { get; } = [];

    public Task<Result<IReadOnlyList<Hit>>> RunOnSnippetAsync(IReadOnlyList<RuleCheck> rules, string snippet, CancellationToken cancellationToken)
    {
        SnippetRuns.Add((rules, snippet));
        var ids = rules.Select(rule => rule.RuleId).ToHashSet(StringComparer.Ordinal);
        IReadOnlyList<Hit> hits = [.. SnippetHits.GetValueOrDefault(snippet, []).Where(hit => ids.Contains(hit.RuleId)).Select(hit => hit with { File = "" })];
        return Task.FromResult(Result<IReadOnlyList<Hit>>.Success(hits));
    }
}

/// <summary>
/// The session's model when there is one, else a model per file from <see cref="ByFile"/>, else <c>unknown</c>; records
/// what it was asked, and fails when <see cref="Failure"/> is set.
/// </summary>
internal sealed class FakeAttributor : IModelAttributor
{
    public Dictionary<string, string> ByFile { get; } = new(StringComparer.Ordinal);

    public List<ModelAttributionInput> Asked { get; } = [];

    public Error? Failure { get; set; }

    public Task<Result<string>> AttributeAsync(ModelAttributionInput input, CancellationToken cancellationToken)
    {
        Asked.Add(input);
        return Task.FromResult(Failure is { } failure
            ? Result<string>.Failure(failure)
            : Result<string>.Success(input.SessionModel ?? ByFile.GetValueOrDefault(input.File.Value, "unknown")));
    }
}

/// <summary>The violations table in memory, with the key, line update and lifecycle of <c>SqliteViolationStore</c>.</summary>
internal sealed class MemoryViolationStore : IViolationStore
{
    public List<Violation> Rows { get; } = [];

    public int RecordCalls { get; private set; }

    public Task<Result<IReadOnlyList<Violation>>> RecordAsync(IReadOnlyList<NewViolation> violations, CancellationToken cancellationToken)
    {
        RecordCalls++;
        var stored = new List<Violation>();
        foreach (var violation in violations)
        {
            var index = Rows.FindIndex(row => row.RuleId == violation.RuleId && row.File == violation.File.Value
                && row.SessionId == violation.SessionId && row.Source == violation.Source
                && row.ContentHash == violation.ContentHash && row.Occurrence == violation.Occurrence);
            if (index >= 0)
            {
                Rows[index] = Rows[index] with { Line = violation.Line };
                stored.Add(Rows[index]);
                continue;
            }

            var row = new Violation(
                Rows.Count + 1, violation.RuleId, violation.Mode, violation.Model.Value, violation.Tool, violation.Source,
                violation.SessionId, violation.File.Value, violation.Line, violation.ContentHash, violation.Occurrence,
                violation.Timestamp, violation.Status, violation.Reason?.Value);
            Rows.Add(row);
            stored.Add(row);
        }

        return Task.FromResult(Result<IReadOnlyList<Violation>>.Success(stored));
    }

    public Task<Result<Violation?>> GetAsync(long id, CancellationToken cancellationToken) =>
        Task.FromResult(Result<Violation?>.Success(Rows.Find(row => row.Id == id)));

    public Task<Result<IReadOnlyList<Violation>>> ListOpenAsync(
        Redacted<string> file, ViolationSource source, string? sessionId, CancellationToken cancellationToken) =>
        Task.FromResult(Result<IReadOnlyList<Violation>>.Success(
        [
            .. Rows.Where(row => row.File == file.Value && row.Status == ViolationStatus.Open && row.Source == source
                && row.SessionId == sessionId),
        ]));

    public Task<Result<IReadOnlyList<Violation>>> ListMarkedAsync(Redacted<string> file, CancellationToken cancellationToken) =>
        Task.FromResult(Result<IReadOnlyList<Violation>>.Success(
        [
            .. Rows.Where(row => row.File == file.Value && row.Status is ViolationStatus.Wrong or ViolationStatus.NotWanted),
        ]));

    public Task<Result<bool>> TransitionAsync(
        IReadOnlyList<long> ids, ViolationStatus to, Redacted<string>? reason, CancellationToken cancellationToken)
    {
        foreach (var id in ids)
        {
            var index = Rows.FindIndex(row => row.Id == id);
            var moved = ViolationLifecycle.Transition(Rows[index].Status, to);
            if (!moved.IsSuccess)
            {
                return Task.FromResult(Result<bool>.Failure(moved.Error));
            }

            Rows[index] = Rows[index] with { Status = to, Reason = to == ViolationStatus.Open ? null : reason?.Value ?? Rows[index].Reason };
        }

        return Task.FromResult(Result<bool>.Success(true));
    }

    /// <summary>Stores a row as it is, for a state a test starts from.</summary>
    public Violation Seed(Violation row)
    {
        var stored = row with { Id = Rows.Count + 1 };
        Rows.Add(stored);
        return stored;
    }
}

/// <summary>Local demotions in memory; the check runner only reads them.</summary>
internal sealed class FakeHealthStore : IRuleHealthStore
{
    public List<RuleLocalDemotion> Demotions { get; } = [];

    public int Reads { get; private set; }

    public Task<Result<IReadOnlyList<RuleHealth>>> ListHealthAsync(
        DateTimeOffset now, int windowDays, int minSample, CancellationToken cancellationToken) =>
        throw new NotSupportedException("the check runner does not compute health");

    public Task<Result<IReadOnlyList<RuleLocalDemotion>>> ListDemotionsAsync(CancellationToken cancellationToken)
    {
        Reads++;
        return Task.FromResult(Result<IReadOnlyList<RuleLocalDemotion>>.Success([.. Demotions]));
    }

    public Task<Result<bool>> DemoteAsync(RuleLocalDemotion demotion, CancellationToken cancellationToken) =>
        throw new NotSupportedException("the check runner never demotes");

    public Task<Result<bool>> ClearDemotionAsync(string ruleId, CancellationToken cancellationToken) =>
        throw new NotSupportedException("the check runner never clears a demotion");
}

internal sealed class FixedClock(DateTimeOffset now) : IClock
{
    public DateTimeOffset UtcNow => now;
}

/// <summary>Keeps every log entry's level and message.</summary>
internal sealed class RecordingLogger : ILogger
{
    public List<(LogLevel Level, string Message)> Entries { get; } = [];

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
        Entries.Add((logLevel, formatter(state, exception)));
}
