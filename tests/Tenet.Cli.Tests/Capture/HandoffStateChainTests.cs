using System.Diagnostics;
using System.Globalization;
using Tenet.Core.Domain;
using Tenet.Core.Handoff;
using Tenet.Core.Redaction;
using Tenet.Core.Storage;
using Tenet.Handoff.State;

namespace Tenet.Cli.Tests.Capture;

// FR-13, SPEC.md §7.10 (DECISIONS P5-3): the real chain. A transcript is captured by the Claude Code hook into a real
// database, and the handoff state is built from that database through SqliteHandoffStore and HandoffStateBuilder.
public sealed class HandoffStateChainTests : IDisposable
{
    // How many times as long 80 edited files may take as 2, on 5,000 commits. Measured in the T5.3 review: the single
    // pass 1.08 to 1.13, the old scan per file 13.4 to 15.5.
    private const double MaxFilesRatio = 4.0;

    private static readonly IRedactor Redactor = Tenet.Core.Redaction.Redactor.Create([]).Value;

    private readonly CaptureRepository repository = CaptureRepository.Create();

    public void Dispose() => repository.Dispose();

    [Fact]
    public async Task FR13_TheTodoWriteFixture_CapturedByTheHook_GivesTaskDoneAndNextStep()
    {
        repository.WriteFixtureTranscript("todo-write.jsonl");

        Assert.Equal((0, "", ""), repository.Hook("claude-code", "post-tool-use", repository.Payload("PostToolUse")));

        var state = await BuildAsync();
        Assert.Equal("Replace var with let in src/sum.ts and run the tests.", state.Task!.Value);
        Assert.Equal(["Read src/sum.ts"], state.Done.Select(done => done.Value));
        Assert.Equal("Replace var with let", state.NextStep!.Value);
        Assert.Empty(state.HalfDoneFiles);
        Assert.Empty(state.RejectedApproaches);
    }

    // DECISIONS P5-3 a: only the newest TodoWrite is read, so a newer malformed list shadows an older valid one.
    [Fact]
    public async Task FR13_ANewerMalformedTodoWrite_ShadowsTheOlderValidOne()
    {
        repository.WriteFixtureTranscript("todo-write.jsonl");
        repository.AppendTranscript(
            """{"parentUuid":"u-3","isSidechain":false,"message":{"model":"claude-haiku-5-5","id":"msg_3","type":"message","role":"assistant","content":[{"type":"tool_use","id":"toolu_3","name":"TodoWrite","input":{"todos":[{"content":"Read src/sum.ts","status":"completed"},{"content":"Run the tests"}]}}]},"type":"assistant","uuid":"a-3","timestamp":"2026-12-12T09:00:09.000Z"}""");

        Assert.Equal((0, "", ""), repository.Hook("claude-code", "post-tool-use", repository.Payload("PostToolUse")));

        var state = await BuildAsync();
        Assert.Empty(state.Done);
        Assert.Null(state.NextStep);
        Assert.Equal("Replace var with let in src/sum.ts and run the tests.", state.Task!.Value);
    }

    // The post-tool-use hook will call the builder (T5.4), so the half-done query must read the commits once, not once
    // per edited file. A wall-clock bound would depend on the machine, so the test compares two builds on the same
    // machine: 5,000 recorded commits with 80 edited files against the same history with 2. One pass over the commits
    // costs about the same for both; a scan per file costs many times as much for 80 files. The two builds take turns,
    // and the fastest of each is compared, so a busy moment of the machine does not land on one side only. The measured
    // times are written to the test output.
    [Fact]
    public async Task FR13_HalfDoneFiles_ReadTheCommitsOnce_NotOncePerEditedFile()
    {
        using var few = CaptureRepository.Create();
        await CaptureHistoryAsync(few, editedFiles: 2);
        await CaptureHistoryAsync(repository, editedFiles: 80);

        var fewState = await BuildAsync(few);
        var manyState = await BuildAsync(repository);
        var fewTime = TimeSpan.MaxValue;
        var manyTime = TimeSpan.MaxValue;
        for (var run = 0; run < 5; run++)
        {
            fewTime = Min(fewTime, await TimeBuildAsync(few));
            manyTime = Min(manyTime, await TimeBuildAsync(repository));
        }

        var ratio = manyTime.TotalMilliseconds / fewTime.TotalMilliseconds;
        TestContext.Current.TestOutputHelper?.WriteLine(
            $"fastest of 5 builds: 2 files {fewTime.TotalMilliseconds:F1} ms, 80 files {manyTime.TotalMilliseconds:F1} ms, ratio {ratio:F2}");
        Assert.Single(fewState.HalfDoneFiles);
        Assert.Equal(40, manyState.HalfDoneFiles.Count);
        Assert.True(ratio < MaxFilesRatio, $"80 edited files took {ratio:F2} times as long as 2");
    }

    private static TimeSpan Min(TimeSpan left, TimeSpan right) => left < right ? left : right;

    private static async Task CaptureHistoryAsync(CaptureRepository target, int editedFiles)
    {
        target.WriteFixtureTranscript("todo-write.jsonl");
        Assert.Equal((0, "", ""), target.Hook("claude-code", "post-tool-use", target.Payload("PostToolUse")));
        await AddHistoryAsync(target, commits: 5000, editedFiles);
    }

    private static async Task<TimeSpan> TimeBuildAsync(CaptureRepository target)
    {
        var watch = Stopwatch.StartNew();
        await BuildAsync(target);
        return watch.Elapsed;
    }

    private Task<HandoffState> BuildAsync() => BuildAsync(repository);

    private static async Task<HandoffState> BuildAsync(CaptureRepository target)
    {
        var built = await new HandoffStateBuilder(new SqliteHandoffStore(target.Connections), Redactor)
            .BuildAsync(CaptureRepository.SessionId, CaptureRepository.Token);
        Assert.True(built.IsSuccess);
        return built.Value;
    }

    // Commits are written in one transaction straight into the table, so the setup is fast. The even edited files are
    // committed after their edit (not half-done); the odd ones only before it (half-done).
    private static async Task AddHistoryAsync(CaptureRepository target, int commits, int editedFiles)
    {
        var start = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var editedAt = start.AddMinutes(commits / 2);
        var aiEdits = new SqliteAiEditStore(target.Connections);
        for (var file = 0; file < editedFiles; file++)
        {
            Assert.True((await aiEdits.AddAsync(
                new NewAiEdit(
                    CaptureRepository.SessionId, 1_000_000 + file, 0, Redactor.Redact("m"), Redactor.Redact($"src/edited{file}.ts"),
                    null, Redactor.Redact("x"), editedAt, AiEditSource.Live),
                CaptureRepository.Token)).Value);
        }

        await using var connection = await target.Connections.OpenAsync(CaptureRepository.Token);
        await using var transaction = connection.BeginTransaction();
        await using var insert = connection.CreateCommand();
        insert.Transaction = transaction;
        insert.CommandText =
            "INSERT INTO commits (sha, patch_id, ts, author, message, files_json) VALUES ($sha, NULL, $ts, 'a', 'm', $files);";
        var sha = insert.Parameters.Add("$sha", Microsoft.Data.Sqlite.SqliteType.Text);
        var ts = insert.Parameters.Add("$ts", Microsoft.Data.Sqlite.SqliteType.Text);
        var files = insert.Parameters.Add("$files", Microsoft.Data.Sqlite.SqliteType.Text);
        for (var i = 0; i < commits; i++)
        {
            var file = i % editedFiles;
            var late = i >= commits / 2;
            var listed = late && file % 2 == 1 ? $"src/other{i}.ts" : $"src/edited{file}.ts";
            sha.Value = i.ToString("x40", CultureInfo.InvariantCulture);
            ts.Value = start.AddMinutes(i).AddSeconds(1).ToString("O", CultureInfo.InvariantCulture);
            files.Value = $"[\"{listed}\",\"src/unrelated{i}.ts\",\"docs/readme{i % 7}.md\"]";
            await insert.ExecuteNonQueryAsync(CaptureRepository.Token);
        }

        await transaction.CommitAsync(CaptureRepository.Token);
    }
}
