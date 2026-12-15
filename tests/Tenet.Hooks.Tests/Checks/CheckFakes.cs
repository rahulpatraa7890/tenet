using System.Text.Json;
using Microsoft.Extensions.Logging;
using Tenet.Core.Checks;
using Tenet.Core.Domain;
using Tenet.Core.Git;
using Tenet.Core.Processes;
using Tenet.Core.Redaction;
using Tenet.Core.Repository;
using Tenet.Core.Results;
using Tenet.Core.Storage;

namespace Tenet.Hooks.Tests.Checks;

/// <summary>Rule files held in memory; a folder failure when <see cref="FolderError"/> is set.</summary>
internal sealed class FakeRuleFiles : IRuleFileStore
{
    public List<RuleFile> Rules { get; } = [];

    public List<RuleFileFailure> Failures { get; } = [];

    public Error? FolderError { get; set; }

    public static RuleFile Rule(string id, RuleMode mode, string glob = "src/**/*.ts")
    {
        using var document = JsonDocument.Parse("""{"pattern": "db.query()"}""");
        return new RuleFile(
            id, "s", "r", mode, [new WordsOrigin("you")], new RuleBacktest(0, 0), "you", new DateOnly(2026, 12, 15),
            new RuleCheck(id, "typescript", [glob], document.RootElement.Clone()), null, "Use a repository.");
    }

    public Task<Result<RuleFileSet>> LoadAllAsync(CancellationToken cancellationToken) => Task.FromResult(
        FolderError is { } error ? Result<RuleFileSet>.Failure(error) : Result<RuleFileSet>.Success(new RuleFileSet(Rules, Failures)));

    public Task<Result> SaveAsync(RuleFile rule, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<Result<RuleTestFile?>> LoadTestsAsync(string ruleId, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<Result<RuleTestFileSet>> LoadAllTestsAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<Result> SaveTestsAsync(
        string ruleId, IReadOnlyList<Redacted<string>> valid, IReadOnlyList<Redacted<string>> invalid, CancellationToken cancellationToken) =>
        throw new NotSupportedException();
}

/// <summary>A check runner that records each request and answers with <see cref="Result"/>.</summary>
internal sealed class FakeRunner : ICheckRunner
{
    public List<CheckRunRequest> Requests { get; } = [];

    public Result<CheckRunResult> Result { get; set; } = Result<CheckRunResult>.Success(new CheckRunResult([], [], [], []));

    public Task<Result<CheckRunResult>> RunAsync(CheckRunRequest request, CancellationToken cancellationToken)
    {
        Requests.Add(request);
        return Task.FromResult(Result);
    }

    public static ReportedViolation Reported(long id, string ruleId, string file, int line, RuleMode mode) => new(
        new FailureMessageItem(id, ruleId, Redactor.Create([]).Value.Redact(file), line, Redactor.Create([]).Value.Redact("Use a repository.")),
        mode,
        null);
}

/// <summary>Sessions held in memory; only <see cref="GetAsync"/> is used by the checks.</summary>
internal sealed class FakeSessions : ISessionStore
{
    public Dictionary<string, Session> Stored { get; } = new(StringComparer.Ordinal);

    public Error? GetError { get; set; }

    public Task<Result<bool>> AddAsync(NewSession session, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<Result<Session?>> GetAsync(string id, CancellationToken cancellationToken) => Task.FromResult(
        GetError is { } error ? Result<Session?>.Failure(error) : Result<Session?>.Success(Stored.GetValueOrDefault(id)));

    public Task<Result<bool>> NoteTranscriptMissingAsync(string sessionId, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<Result<bool>> UpdateStateAsync(
        string sessionId, Redacted<string>? model, SessionStatus status, DateTimeOffset at, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<Result<IReadOnlyList<Session>>> ListWithTranscriptAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
}

/// <summary>Files held in memory by full path; a path in <see cref="Links"/> is refused as a link.</summary>
internal sealed class FakeFiles : IGuardedFiles
{
    public Dictionary<string, string> Texts { get; } = new(StringComparer.Ordinal);

    public HashSet<string> Links { get; } = new(StringComparer.Ordinal);

    public HashSet<string> TooLarge { get; } = new(StringComparer.Ordinal);

    public Result<string?> ReadText(string baseFolder, string path, int maxBytes) =>
        Links.Contains(path) ? Result<string?>.Failure(new Error(ErrorCode.PathIsLink, "link"))
        : TooLarge.Contains(path) ? Result<string?>.Failure(new Error(ErrorCode.FileNotEditable, "too large"))
        : Result<string?>.Success(Texts.GetValueOrDefault(path));

    public Result WriteText(string baseFolder, string path, string text, bool executable) => throw new NotSupportedException();

    public Result CreateText(string baseFolder, string path, string text) => throw new NotSupportedException();
}

/// <summary>git's two diffs held in memory; every other call is not used by the checks.</summary>
internal sealed class FakeGit : IGitClient
{
    public List<DiffHunk> Staged { get; } = [];

    public List<DiffHunk> WorkingTree { get; } = [];

    public Error? DiffError { get; set; }

    public List<(string Call, int MaxOutputBytes)> Calls { get; } = [];

    public Task<Result<IReadOnlyList<DiffHunk>>> StagedDiffAsync(int maxOutputBytes, CancellationToken cancellationToken)
    {
        Calls.Add(("staged", maxOutputBytes));
        return Task.FromResult(DiffError is { } error ? Result<IReadOnlyList<DiffHunk>>.Failure(error) : Result<IReadOnlyList<DiffHunk>>.Success(Staged));
    }

    public Task<Result<IReadOnlyList<DiffHunk>>> DiffAsync(int maxOutputBytes, CancellationToken cancellationToken)
    {
        Calls.Add(("working-tree", maxOutputBytes));
        return Task.FromResult(DiffError is { } error ? Result<IReadOnlyList<DiffHunk>>.Failure(error) : Result<IReadOnlyList<DiffHunk>>.Success(WorkingTree));
    }

    public Task<Result<IReadOnlyList<Commit>>> LogAsync(string revision, int maxCount, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<Result<IReadOnlyList<Commit>>> LogAsync(string revision, DateTimeOffset since, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<Result<string>> ShowFileAsync(string revision, string path, int maxOutputBytes, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<Result<GitHooksLocation>> HooksLocationAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<Result<Version>> VersionAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<Result<bool>> HasHeadCommitAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<Result<string?>> UserNameAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
}

/// <summary>Records each status move; only <see cref="TransitionAsync"/> is used by the pre-commit check.</summary>
internal sealed class FakeViolations : IViolationStore
{
    public List<(IReadOnlyList<long> Ids, ViolationStatus To, string? Reason)> Moves { get; } = [];

    public Task<Result<bool>> TransitionAsync(IReadOnlyList<long> ids, ViolationStatus to, Redacted<string>? reason, CancellationToken cancellationToken)
    {
        Moves.Add((ids, to, reason?.Value));
        return Task.FromResult(Result<bool>.Success(true));
    }

    public Task<Result<IReadOnlyList<Violation>>> RecordAsync(IReadOnlyList<NewViolation> violations, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<Result<Violation?>> GetAsync(long id, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<Result<IReadOnlyList<Violation>>> ListOpenAsync(
        Redacted<string> file, ViolationSource source, string? sessionId, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<Result<IReadOnlyList<Violation>>> ListMarkedAsync(Redacted<string> file, CancellationToken cancellationToken) =>
        throw new NotSupportedException();
}

/// <summary>Environment variables held in memory.</summary>
internal sealed class FakeEnvironment : IEnvironmentVariables
{
    public Dictionary<string, string> Values { get; } = new(StringComparer.Ordinal);

    public string? Get(string name) => Values.GetValueOrDefault(name);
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
