using Tenet.Core.Domain;
using Tenet.Core.Handoff;
using Tenet.Core.Redaction;
using Tenet.Core.Results;
using Tenet.Core.Storage;
using Tenet.Core.Time;
using Tenet.Handoff.Tests.AgentsBlock;
using Tenet.Handoff.Writer;

namespace Tenet.Handoff.Tests.Writer;

// FR-14, SPEC.md §5.6, §7.10 (DECISIONS W4-f T5.4-2 … T5.4-5): HANDOFF.md from the stored handoffs, with fakes.
public sealed class HandoffWriterTests
{
    private const string Root = "/repo";
    private const string First = "8506cba0-dc2b-4887-9581-6f49ac931a35";
    private const string Second = "0b9d6c2e-6f1a-4c3e-9a51-2f7d8e4b1a01";
    private static readonly string AwsKey = "AKIA" + new string('Q', 16);
    private static readonly DateTimeOffset Now = new(2026, 12, 15, 12, 0, 0, TimeSpan.Zero);

    private readonly FakeHandoffStore handoffs = new();
    private readonly FakeSessionStore sessions = new();
    private readonly FakeGuardedFiles files = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static string HandoffPath => Path.Combine(Root, ".tenet", "HANDOFF.md");

    private IHandoffWriter Writer() =>
        new HandoffWriter(Root, handoffs, sessions, files, Redactor.Create([]).Value, new FixedClock(Now));

    [Fact]
    public async Task FR14_Write_RendersTheStoredHandoffs_ToTenetHandoffMd()
    {
        sessions.Add(First, AiTool.ClaudeCode, "claude-opus-5-5");
        handoffs.Rows.Add(Row(First, Now.AddMinutes(-3), task: "Fix sum.ts"));

        var written = await Writer().WriteAsync(Token);

        Assert.True(written.IsSuccess);
        Assert.Equal(1, files.Writes);
        Assert.Equal(
            "# Handoff\n"
            + $"## Session {First} — claude-code / claude-opus-5-5 — updated 2026-12-15 11:57 UTC\n"
            + "**Task:** Fix sum.ts\n**Done:** —\n**Next step:** —\n**Half-done files:** —\n**Rejected approaches:** —\n"
            + "**Warnings for claude-opus-5-5:** —\n",
            files.Texts[HandoffPath]);
    }

    // DECISIONS W4-f T5.4-2: every session updated in the last 7 days, newest first, whatever its status.
    [Fact]
    public async Task FR14_TwoParallelSessions_GiveTwoSections_NewestFirst_FromTheLast7Days()
    {
        sessions.Add(First, AiTool.ClaudeCode, "claude-opus-5-5", SessionStatus.Ended);
        sessions.Add(Second, AiTool.Cursor, "gpt-6");
        handoffs.Rows.Add(Row(Second, Now.AddMinutes(-1)));
        handoffs.Rows.Add(Row(First, Now.AddDays(-2)));

        var text = (await Writer().RenderAsync(Token)).Value;

        Assert.Equal(Now.AddDays(-7), handoffs.Since);
        var second = text.IndexOf($"## Session {Second} — cursor / gpt-6 —", StringComparison.Ordinal);
        var first = text.IndexOf($"## Session {First} — claude-code / claude-opus-5-5 —", StringComparison.Ordinal);
        Assert.True(second > 0 && first > second, text);
    }

    // A handoff whose session is not stored (it cannot happen with the schema's foreign key) is left out.
    [Fact]
    public async Task FR14_AHandoffWithoutItsSession_IsLeftOut()
    {
        handoffs.Rows.Add(Row(First, Now));

        Assert.Equal("# Handoff\nNo session in the last 7 days.\n", (await Writer().RenderAsync(Token)).Value);
    }

    // R-SEC-1: the stored text is redacted again before it is written, also the model in the header.
    [Fact]
    public async Task FR14_EveryStoredText_IsRedactedAgainBeforeItIsWritten()
    {
        sessions.Add(First, AiTool.ClaudeCode, "model-" + AwsKey);
        handoffs.Rows.Add(Row(First, Now, task: AwsKey, done: [AwsKey], next: AwsKey, files: [AwsKey], rejected: [AwsKey]));

        var written = await Writer().WriteAsync(Token);

        Assert.True(written.IsSuccess);
        var text = files.Texts[HandoffPath];
        Assert.DoesNotContain(AwsKey, text, StringComparison.Ordinal);
        Assert.Equal(7, text.Split("[REDACTED:aws-key]").Length - 1);
    }

    [Fact]
    public async Task FR14_Render_WritesNothing()
    {
        sessions.Add(First, AiTool.ClaudeCode, "claude-opus-5-5");
        handoffs.Rows.Add(Row(First, Now));

        Assert.True((await Writer().RenderAsync(Token)).IsSuccess);
        Assert.Equal(0, files.Writes);
    }

    [Fact]
    public async Task FR14_ABusyDatabase_IsReturned_AndNothingIsWritten()
    {
        handoffs.Failure = new Error(ErrorCode.DatabaseBusy, "locked");

        var written = await Writer().WriteAsync(Token);

        Assert.Equal(ErrorCode.DatabaseBusy, written.Error.Code);
        Assert.Equal(0, files.Writes);
    }

    [Fact]
    public async Task FR14_ASessionReadFailure_IsReturned_AndNothingIsWritten()
    {
        handoffs.Rows.Add(Row(First, Now));
        sessions.Failure = new Error(ErrorCode.DatabaseBusy, "locked");

        var written = await Writer().WriteAsync(Token);

        Assert.Equal(ErrorCode.DatabaseBusy, written.Error.Code);
        Assert.Equal(0, files.Writes);
    }

    // SPEC.md §5.7: the file goes through IGuardedFiles, which refuses links; its failure is the writer's failure.
    [Fact]
    public async Task FR14_ARefusedWrite_IsReturned()
    {
        sessions.Add(First, AiTool.ClaudeCode, "claude-opus-5-5");
        handoffs.Rows.Add(Row(First, Now));
        files.WriteFailure = new Error(ErrorCode.PathIsLink, "a link");

        var written = await Writer().WriteAsync(Token);

        Assert.Equal(ErrorCode.PathIsLink, written.Error.Code);
    }

    private static Tenet.Core.Domain.Handoff Row(
        string sessionId,
        DateTimeOffset updatedAt,
        string? task = null,
        string[]? done = null,
        string? next = null,
        string[]? files = null,
        string[]? rejected = null) =>
        new(0, sessionId, task, done ?? [], next, files ?? [], rejected ?? [], updatedAt);

    private sealed class FixedClock(DateTimeOffset now) : IClock
    {
        public DateTimeOffset UtcNow => now;
    }

    private sealed class FakeHandoffStore : IHandoffStore
    {
        public List<Tenet.Core.Domain.Handoff> Rows { get; } = [];

        public DateTimeOffset? Since { get; private set; }

        public Error? Failure { get; set; }

        public Task<Result> SaveAsync(HandoffState state, DateTimeOffset updatedAt, CancellationToken cancellationToken) =>
            throw new NotSupportedException("the writer only reads the handoffs");

        public Task<Result<IReadOnlyList<Tenet.Core.Domain.Handoff>>> ListUpdatedSinceAsync(DateTimeOffset since, CancellationToken cancellationToken)
        {
            Since = since;
            return Task.FromResult(Failure is { } failure
                ? Result<IReadOnlyList<Tenet.Core.Domain.Handoff>>.Failure(failure)
                : Result<IReadOnlyList<Tenet.Core.Domain.Handoff>>.Success(
                    [.. Rows.Where(row => row.UpdatedAt >= since).OrderByDescending(row => row.UpdatedAt)]));
        }
    }

    private sealed class FakeSessionStore : ISessionStore
    {
        private readonly Dictionary<string, Session> stored = new(StringComparer.Ordinal);

        public Error? Failure { get; set; }

        public void Add(string id, AiTool tool, string model, SessionStatus status = SessionStatus.Active) =>
            stored[id] = new Session(id, tool, model, null, 0, Now.AddHours(-1), null, status);

        public Task<Result<Session?>> GetAsync(string id, CancellationToken cancellationToken) => Task.FromResult(
            Failure is { } failure
                ? Result<Session?>.Failure(failure)
                : Result<Session?>.Success(stored.TryGetValue(id, out var session) ? session : null));

        public Task<Result<bool>> AddAsync(NewSession session, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<Result<bool>> NoteTranscriptMissingAsync(string sessionId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<Result<bool>> UpdateStateAsync(
            string sessionId, Redacted<string>? model, SessionStatus status, DateTimeOffset at, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<Result<IReadOnlyList<Session>>> ListWithTranscriptAsync(CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
