using Tenet.Core.Handoff;
using Tenet.Core.Redaction;
using Tenet.Core.Results;
using Tenet.Core.Storage;
using Tenet.Handoff.State;

namespace Tenet.Handoff.Tests.State;

// FR-13: the handoff state of a session, built from stored state only (SPEC.md §7.10; DECISIONS P5-3).
public sealed class HandoffStateBuilderTests
{
    private const string Session = "0b9d6c2e-6f1a-4c3e-9a51-2f7d8e4b1a01";
    private static readonly string AwsKey = "AKIA" + new string('Q', 16);
    private static readonly DateTimeOffset At = new(2026, 12, 12, 10, 0, 0, TimeSpan.Zero);

    private readonly FakeSource source = new();

    // The newest TodoWrite input of tests/fixtures/claude-code/todo-write.jsonl.
    private const string FixtureTodos =
        """{"todos":[{"content":"Read src/sum.ts","status":"completed","activeForm":"Reading src/sum.ts"},{"content":"Replace var with let","status":"in_progress","activeForm":"Replacing var with let"},{"content":"Run the tests","status":"pending","activeForm":"Running the tests"}]}""";

    [Fact]
    public async Task FR13_ASessionWithNoData_GivesAStateWithNoData()
    {
        var state = await BuildAsync();

        Assert.Equal(Session, state.SessionId);
        Assert.Null(state.Task);
        Assert.Null(state.NextStep);
        Assert.Empty(state.Done);
        Assert.Empty(state.HalfDoneFiles);
        Assert.Empty(state.RejectedApproaches);
    }

    [Fact]
    public async Task FR13_Task_IsTheNewestUserMessage()
    {
        source.UserMessage = "Replace var with let in sum.ts.";

        Assert.Equal("Replace var with let in sum.ts.", (await BuildAsync()).Task!.Value);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  \n\t")]
    public async Task FR13_ABlankTask_IsNoData(string text)
    {
        source.UserMessage = text;

        Assert.Null((await BuildAsync()).Task);
    }

    [Fact]
    public async Task FR13_Task_IsCutToItsFirst2000Characters()
    {
        source.UserMessage = new string('a', 2000) + "b";

        Assert.Equal(new string('a', 2000), (await BuildAsync()).Task!.Value);
    }

    [Fact]
    public async Task FR13_TheCut_NeverSplitsASurrogatePair()
    {
        source.UserMessage = new string('a', 1999) + "\U0001F600" + "b";

        Assert.Equal(new string('a', 1999), (await BuildAsync()).Task!.Value);
    }

    // DECISIONS SEC-a, P5-3 h: redacted first, so a secret across the cut is never left as a matchless head.
    [Fact]
    public async Task FR13_Task_IsRedactedBeforeItIsCut()
    {
        source.UserMessage = new string('a', 1989) + " " + AwsKey + " tail";

        var task = (await BuildAsync()).Task!.Value;

        Assert.DoesNotContain("AKIAQQ", task, StringComparison.Ordinal);
        Assert.StartsWith(new string('a', 1989) + " [REDACTED", task, StringComparison.Ordinal);
        Assert.True(task.Length <= 2000);
    }

    [Fact]
    public async Task FR13_DoneAndNext_ComeFromTheNewestTodoWrite()
    {
        source.TodoInput = FixtureTodos;

        var state = await BuildAsync();

        Assert.Equal(["Read src/sum.ts"], Values(state.Done));
        Assert.Equal("Replace var with let", state.NextStep!.Value);
        Assert.Equal("TodoWrite", source.AskedTool);
    }

    [Fact]
    public async Task FR13_DoneKeepsListOrder_AndNextIsTheFirstNotCompleted()
    {
        source.TodoInput =
            """{"todos":[{"content":"one","status":"completed"},{"content":"two","status":"pending"},{"content":"three","status":"completed"},{"content":"four","status":"in_progress"}]}""";

        var state = await BuildAsync();

        Assert.Equal(["one", "three"], Values(state.Done));
        Assert.Equal("two", state.NextStep!.Value);
    }

    [Fact]
    public async Task FR13_AllCompleted_HasNoNextStep()
    {
        source.TodoInput = """{"todos":[{"content":"one","status":"completed"}]}""";

        var state = await BuildAsync();

        Assert.Equal(["one"], Values(state.Done));
        Assert.Null(state.NextStep);
    }

    [Fact]
    public async Task FR13_BlankTodoContent_IsSkipped()
    {
        source.TodoInput =
            """{"todos":[{"content":" ","status":"completed"},{"content":"","status":"pending"},{"content":"real","status":"pending"}]}""";

        var state = await BuildAsync();

        Assert.Empty(state.Done);
        Assert.Equal("real", state.NextStep!.Value);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("""{"todo":[]}""")]
    [InlineData("""{"todos":{}}""")]
    [InlineData("""{"todos":[{"content":"one","status":"completed"},"two"]}""")]
    [InlineData("""{"todos":[{"content":"one","status":"completed"},{"content":"two"}]}""")]
    [InlineData("""{"todos":[{"content":"one","status":"completed"},{"content":2,"status":"pending"}]}""")]
    [InlineData("""{"todos":[{"content":"one","status":"completed"},{"content":"two","status":null}]}""")]
    public async Task FR13_ATodoListNotOfThatShape_IsNoDataForBothFields(string input)
    {
        source.TodoInput = input;

        var state = await BuildAsync();

        Assert.Empty(state.Done);
        Assert.Null(state.NextStep);
    }

    [Fact]
    public async Task FR13_HalfDone_IsAFileEditedAfterItsNewestCommit_OrNeverCommitted_SortedOrdinally()
    {
        source.EditedFiles =
        [
            new EditedFile("src/b.ts", At.AddMinutes(2), At.AddMinutes(1)),
            new EditedFile("src/committed.ts", At, At.AddMinutes(1)),
            new EditedFile("src/same-time.ts", At, At),
            new EditedFile("Src/new.ts", At, null),
            new EditedFile("src/a.ts", At, null),
        ];

        Assert.Equal(["Src/new.ts", "src/a.ts", "src/b.ts"], Values((await BuildAsync()).HalfDoneFiles));
    }

    [Fact]
    public async Task FR13_Rejected_SkipsBlanks_RemovesDuplicates_AndKeepsTheNewestTen_OldestFirst()
    {
        source.RuleStatements =
        [
            "dup", "", "s1", "dup", "s2", "s3", " ", "s4", "s5", "s6", "s7", "s8", "s9", "s10", "s1",
        ];

        Assert.Equal(
            ["s1", "s2", "s3", "s4", "s5", "s6", "s7", "s8", "s9", "s10"],
            Values((await BuildAsync()).RejectedApproaches));
    }

    // R-SEC-1, P5-3 h: every value is redacted again before it is stored.
    [Fact]
    public async Task FR15_EveryValue_IsRedactedAgain()
    {
        source.UserMessage = "task " + AwsKey;
        source.TodoInput =
            "{\"todos\":[{\"content\":\"done " + AwsKey + "\",\"status\":\"completed\"},{\"content\":\"next " + AwsKey + "\",\"status\":\"pending\"}]}";
        source.EditedFiles = [new EditedFile("src/" + AwsKey + ".ts", At, null)];
        source.RuleStatements = ["rule " + AwsKey];

        var state = await BuildAsync();

        string[] values =
        [
            state.Task!.Value, state.NextStep!.Value, .. Values(state.Done), .. Values(state.HalfDoneFiles),
            .. Values(state.RejectedApproaches),
        ];
        Assert.Equal(5, values.Length);
        Assert.All(values, value => Assert.DoesNotContain(AwsKey, value, StringComparison.Ordinal));
    }

    [Fact]
    public async Task AStoreFailure_IsReturned()
    {
        source.Failure = new Error(ErrorCode.DatabaseBusy, "busy");

        var built = await new HandoffStateBuilder(source, Redactor.Create([]).Value).BuildAsync(Session, Token);

        Assert.Equal(ErrorCode.DatabaseBusy, built.Error.Code);
    }

    private async Task<HandoffState> BuildAsync()
    {
        var built = await new HandoffStateBuilder(source, Redactor.Create([]).Value).BuildAsync(Session, Token);
        Assert.True(built.IsSuccess);
        Assert.All(source.AskedSessions, asked => Assert.Equal(Session, asked));
        return built.Value;
    }

    private static string[] Values(IReadOnlyList<Redacted<string>> values) => [.. values.Select(value => value.Value)];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private sealed class FakeSource : IHandoffSourceStore
    {
        public string? UserMessage { get; set; }

        public string? TodoInput { get; set; }

        public IReadOnlyList<EditedFile> EditedFiles { get; set; } = [];

        public IReadOnlyList<string> RuleStatements { get; set; } = [];

        public Error? Failure { get; set; }

        public string? AskedTool { get; private set; }

        public List<string> AskedSessions { get; } = [];

        public Task<Result<string?>> GetNewestUserMessageAsync(string sessionId, CancellationToken cancellationToken) =>
            Answer(sessionId, UserMessage);

        public Task<Result<string?>> GetNewestToolInputAsync(string sessionId, string toolName, CancellationToken cancellationToken)
        {
            AskedTool = toolName;
            return Answer(sessionId, TodoInput);
        }

        public Task<Result<IReadOnlyList<EditedFile>>> ListEditedFilesAsync(string sessionId, CancellationToken cancellationToken) =>
            Answer(sessionId, EditedFiles);

        public Task<Result<IReadOnlyList<string>>> ListChatRuleStatementsAsync(string sessionId, CancellationToken cancellationToken) =>
            Answer(sessionId, RuleStatements);

        private Task<Result<T>> Answer<T>(string sessionId, T value)
        {
            AskedSessions.Add(sessionId);
            return Task.FromResult(Failure is { } error ? Result<T>.Failure(error) : Result<T>.Success(value));
        }
    }
}
