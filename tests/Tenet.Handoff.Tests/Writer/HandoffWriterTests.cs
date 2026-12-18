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
    private readonly FakeGuardedFiles files = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static string HandoffPath => Path.Combine(Root, ".tenet", "HANDOFF.md");

    private IHandoffWriter Writer() =>
        new HandoffWriter(Root, handoffs, files, Redactor.Create([]).Value, new FixedClock(Now));

    [Fact]
    public async Task FR14_Write_RendersTheStoredHandoffs_ToTenetHandoffMd()
    {
        handoffs.Rows.Add(Row(First, "claude-code", "claude-opus-5-5", Now.AddMinutes(-3), task: "Fix sum.ts"));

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
        handoffs.Rows.Add(Row(Second, "cursor", "gpt-6", Now.AddMinutes(-1)));
        handoffs.Rows.Add(Row(First, "claude-code", "claude-opus-5-5", Now.AddDays(-2)));

        var text = (await Writer().RenderAsync(Token)).Value;

        Assert.Equal(Now.AddDays(-7), handoffs.Since);
        var second = text.IndexOf($"## Session {Second} — cursor / gpt-6 —", StringComparison.Ordinal);
        var first = text.IndexOf($"## Session {First} — claude-code / claude-opus-5-5 —", StringComparison.Ordinal);
        Assert.True(second > 0 && first > second, text);
    }

    // T5.4 review: one bounded read; never more rows than the 64 KiB file can hold.
    [Fact]
    public async Task FR14_TheRead_IsLimitedToWhatTheFileCanHold()
    {
        await Writer().RenderAsync(Token);

        Assert.Equal(HandoffText.MaxSections, handoffs.Limit);
    }

    // R-SEC-1: the stored text is redacted again before it is written, also the model in the header.
    [Fact]
    public async Task FR14_EveryStoredText_IsRedactedAgainBeforeItIsWritten()
    {
        handoffs.Rows.Add(Row(First, "claude-code", "model-" + AwsKey, Now, task: AwsKey, done: [AwsKey], next: AwsKey, files: [AwsKey], rejected: [AwsKey]));

        var written = await Writer().WriteAsync(Token);

        Assert.True(written.IsSuccess);
        var text = files.Texts[HandoffPath];
        Assert.DoesNotContain(AwsKey, text, StringComparison.Ordinal);
        Assert.Equal(7, text.Split("[REDACTED:aws-key]").Length - 1);
    }

    [Fact]
    public async Task FR14_Render_WritesNothing()
    {
        handoffs.Rows.Add(Row(First, "claude-code", "claude-opus-5-5", Now));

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

    // SPEC.md §5.7: the file goes through IGuardedFiles, which refuses links; its failure is the writer's failure.
    [Fact]
    public async Task FR14_ARefusedWrite_IsReturned()
    {
        handoffs.Rows.Add(Row(First, "claude-code", "claude-opus-5-5", Now));
        files.WriteFailure = new Error(ErrorCode.PathIsLink, "a link");

        var written = await Writer().WriteAsync(Token);

        Assert.Equal(ErrorCode.PathIsLink, written.Error.Code);
    }

    private static SessionHandoff Row(
        string sessionId,
        string tool,
        string model,
        DateTimeOffset updatedAt,
        string? task = null,
        string[]? done = null,
        string? next = null,
        string[]? files = null,
        string[]? rejected = null) =>
        new(new(0, sessionId, task, done ?? [], next, files ?? [], rejected ?? [], updatedAt), tool, model);

    private sealed class FixedClock(DateTimeOffset now) : IClock
    {
        public DateTimeOffset UtcNow => now;
    }

    private sealed class FakeHandoffStore : IHandoffStore
    {
        public List<SessionHandoff> Rows { get; } = [];

        public DateTimeOffset? Since { get; private set; }

        public int? Limit { get; private set; }

        public Error? Failure { get; set; }

        public Task<Result> SaveAsync(HandoffState state, DateTimeOffset updatedAt, CancellationToken cancellationToken) =>
            throw new NotSupportedException("the writer only reads the handoffs");

        public Task<Result<IReadOnlyList<SessionHandoff>>> ListUpdatedSinceAsync(DateTimeOffset since, int limit, CancellationToken cancellationToken)
        {
            Since = since;
            Limit = limit;
            return Task.FromResult(Failure is { } failure
                ? Result<IReadOnlyList<SessionHandoff>>.Failure(failure)
                : Result<IReadOnlyList<SessionHandoff>>.Success(
                    [.. Rows.Where(row => row.Handoff.UpdatedAt >= since).OrderByDescending(row => row.Handoff.UpdatedAt).Take(limit)]));
        }
    }
}
