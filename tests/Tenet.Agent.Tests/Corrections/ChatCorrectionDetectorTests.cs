using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Tenet.Agent.Corrections;
using Tenet.Agent.Llm;
using Tenet.Agent.Tests.Llm;
using Tenet.Core.Domain;
using Tenet.Core.Results;
using Tenet.Core.Storage;

namespace Tenet.Agent.Tests.Corrections;

/// <summary>
/// Chat corrections (SPEC.md §7.3, §9 C1, §9.1 item 1; FR-5; DECISIONS P2-14, P2-16, P2-30) against a real temp-file
/// database, Tenet's own C1 prompt and the scripted fake LLM (R-TEST-4). No request reaches a network.
/// </summary>
public sealed class ChatCorrectionDetectorTests : IAsyncLifetime
{
    private const string S1 = "0b9d6c2e-6f1a-4c3e-9a51-2f7d8e4b1a01";
    private const string S2 = "0b9d6c2e-6f1a-4c3e-9a51-2f7d8e4b1a02";
    private const string File = "src/orders.ts";
    private const string SmallModel = "small-model";
    private const string Yes = """{"isCorrection":true,"ruleStatement":"Log through the logger, never console.log","confidence":0.9}""";
    private const string No = """{"isCorrection":false,"ruleStatement":null,"confidence":0.8}""";
    private static readonly DateTimeOffset T0 = new(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);

    private AgentTestDatabase database = null!;
    private SqliteEventStore events = null!;
    private SqliteAiEditStore aiEdits = null!;
    private SqliteCorrectionStore corrections = null!;
    private ScriptedChatClient llm = null!;
    private LlmCallBudget budget = null!;

    public async ValueTask InitializeAsync()
    {
        database = await AgentTestDatabase.CreateAsync();
        events = new SqliteEventStore(database.Connections);
        aiEdits = new SqliteAiEditStore(database.Connections);
        corrections = new SqliteCorrectionStore(database.Connections);
        llm = new ScriptedChatClient();
        budget = new LlmCallBudget(10);
        var sessions = new SqliteSessionStore(database.Connections);
        foreach (var id in new[] { S1, S2 })
        {
            Assert.True((await sessions.AddAsync(
                new NewSession(id, AiTool.ClaudeCode, database.Redactor.Redact("m"), null, T0), Token)).IsSuccess);
        }
    }

    public ValueTask DisposeAsync()
    {
        database.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task FR05_AMessageThatRejectsTheEdit_IsStoredAsAChatCorrection_WithTheValuesOfP2_30()
    {
        await WriteAsync(S1, 10, File, "const a = 1;\r\nconsole.log(a);\r\n", T0, model: "model-one");
        await MessageAsync(S1, 20, "no, use the logger", T0.AddMinutes(1));
        await EditAsync(S1, 30, File, "console.log(a);", "logger.info(a);", T0.AddMinutes(2));
        llm.Reply(Yes);

        var found = await Detector().DetectAsync(Token);

        Assert.Equal(1, found.Value);
        var stored = Assert.Single(await ChatCorrectionsAsync());
        Assert.Equal(CorrectionSource.Chat, stored.Source);
        Assert.Equal(EvidenceRef.ForChat(S1, 20, 0).Value, stored.EvidenceRef);
        Assert.Equal(S1, stored.SessionId);
        Assert.Equal("model-one", stored.Model);
        Assert.Equal(File, stored.File);
        Assert.Equal("typescript", stored.Language);
        Assert.Equal(T0.AddMinutes(1), stored.Timestamp);
        Assert.Equal("const a = 1;\nconsole.log(a);\n", stored.Before);
        Assert.Equal("const a = 1;\nlogger.info(a);\n", stored.After);
        Assert.Equal("Log through the logger, never console.log", stored.RuleStatement);
        Assert.Null(stored.CommitSha);
        Assert.Empty(await UnjudgedAsync());
    }

    // SPEC.md §9 C1 row; DECISIONS P2-30 (b), (g): the prompt file, then the two data sections and nothing else; the
    // small model, at most 256 output tokens, effort low, no tools (R-SEC-13).
    [Fact]
    public async Task FR05_TheRequest_HoldsOnlyTheMessageAndTheEditsWrittenText()
    {
        await WriteAsync(S1, 10, File, "console.log(a);\n", T0);
        await MessageAsync(S1, 20, "no, use the logger", T0.AddMinutes(1));
        llm.Reply(No);

        await Detector().DetectAsync(Token);

        var (messages, options) = Assert.Single(llm.Requests);
        Assert.Equal([ChatRole.System, ChatRole.User], messages.Select(m => m.Role));
        Assert.Equal(PromptLoader.ForTenet().Load("C1").Text, messages[0].Text);
        Assert.Equal(
            "<data label=\"user_message\">\nno, use the logger\n</data>\n\n<data label=\"ai_edit\">\nconsole.log(a);\n\n</data>",
            messages[1].Text);
        Assert.DoesNotContain(File, messages[1].Text, StringComparison.Ordinal);
        Assert.Equal(256, options!.MaxOutputTokens);
        Assert.Equal(ReasoningEffort.Low, options.Reasoning!.Effort);
        Assert.Null(options.Tools);
    }

    [Fact]
    public async Task FR05_TheEditShown_IsTheMostRecentAiEditBeforeTheMessage()
    {
        await WriteAsync(S1, 10, "src/a.ts", "first();", T0);
        await WriteAsync(S1, 20, "src/b.ts", "second();", T0);
        await MessageAsync(S1, 30, "no, call third()", T0.AddMinutes(1));
        await WriteAsync(S1, 40, "src/c.ts", "later();", T0.AddMinutes(2));
        llm.Reply(Yes);

        await Detector().DetectAsync(Token);

        Assert.Contains("second();", Assert.Single(llm.Requests).Messages[1].Text, StringComparison.Ordinal);
        Assert.Equal("src/b.ts", Assert.Single(await ChatCorrectionsAsync()).File);
    }

    // DECISIONS P2-14, P2-30 (b): the edit is cut to learning.max_correction_lines lines and 4,000 characters when sent;
    // the stored before is the whole written text.
    [Fact]
    public async Task FR05_TheEditSent_IsCutToTheLineAndCharacterLimits_ButBeforeIsStoredInFull()
    {
        var written = string.Join('\n', Enumerable.Range(1, 6).Select(i => $"line{i}();"));
        await WriteAsync(S1, 10, File, written, T0);
        await MessageAsync(S1, 20, "no", T0.AddMinutes(1));
        await WriteAsync(S1, 30, "src/long.ts", new string('x', 5000), T0.AddMinutes(2));
        await MessageAsync(S1, 40, "wrong", T0.AddMinutes(3));
        llm.Reply(Yes).Reply(No);

        await Detector(maxCorrectionLines: 3).DetectAsync(Token);

        Assert.Contains("<data label=\"ai_edit\">\nline1();\nline2();\nline3();\n</data>", llm.Requests[0].Messages[1].Text, StringComparison.Ordinal);
        Assert.Contains($"<data label=\"ai_edit\">\n{new string('x', 4000)}\n</data>", llm.Requests[1].Messages[1].Text, StringComparison.Ordinal);
        Assert.Equal(written, Assert.Single(await ChatCorrectionsAsync()).Before);
    }

    // SPEC.md §7.3; DECISIONS P2-16: a "yes" needs IsCorrection, a statement and Confidence >= 0.5.
    [Theory]
    [InlineData("""{"isCorrection":true,"ruleStatement":"Use the logger","confidence":0.5}""", true)]
    [InlineData("""{"isCorrection":true,"ruleStatement":"Use the logger","confidence":0.49}""", false)]
    [InlineData("""{"isCorrection":true,"ruleStatement":"  ","confidence":0.9}""", false)]
    [InlineData("""{"isCorrection":true,"ruleStatement":null,"confidence":0.9}""", false)]
    [InlineData("""{"isCorrection":false,"ruleStatement":"Use the logger","confidence":0.9}""", false)]
    public async Task FR05_OnlyAYesIsStored_AndEveryAnsweredMessageIsJudged(string reply, bool stored)
    {
        await WriteAsync(S1, 10, File, "console.log(a);", T0);
        await MessageAsync(S1, 20, "hmm, use the logger", T0.AddMinutes(1));
        llm.Reply(reply);

        var found = await Detector().DetectAsync(Token);

        Assert.Equal(stored ? 1 : 0, found.Value);
        Assert.Equal(stored ? 1 : 0, (await ChatCorrectionsAsync()).Count);
        Assert.Empty(await UnjudgedAsync());
    }

    // DECISIONS P2-30 (g): an output outside the record's limits is invalid.
    [Theory]
    [InlineData("""{"isCorrection":true,"ruleStatement":"Use the logger","confidence":1.5}""")]
    [InlineData("""{"isCorrection":true,"ruleStatement":"Use the logger","confidence":-0.1}""")]
    [InlineData("""{"isCorrection":true,"ruleStatement":"Use the\nlogger","confidence":0.9}""")]
    [InlineData("""{"isCorrection":true,"ruleStatement":"Use the\u2028logger","confidence":0.9}""")]
    [InlineData("""{"ruleStatement":"Use the logger","confidence":0.9}""")]
    [InlineData("""{"isCorrection":true,"ruleStatement":"Use the logger"}""")]
    [InlineData("""{"IsCorrection":true,"RuleStatement":"Use the logger","Confidence":0.9}""")]
    [InlineData("yes")]
    public async Task FR05_AnInvalidOutput_IsRetriedTwice_ThenTheMessageIsSkippedAndJudged(string reply)
    {
        await WriteAsync(S1, 10, File, "console.log(a);", T0);
        await MessageAsync(S1, 20, "no, use the logger", T0.AddMinutes(1));
        await MessageAsync(S1, 30, "and never use var", T0.AddMinutes(2));
        llm.Reply(reply).Reply(reply).Reply(reply).Reply(Yes);

        var found = await Detector().DetectAsync(Token);

        Assert.Equal(1, found.Value);
        Assert.Equal(4, llm.Requests.Count);
        Assert.Equal(EvidenceRef.ForChat(S1, 30, 0).Value, Assert.Single(await ChatCorrectionsAsync()).EvidenceRef);
        Assert.Empty(await UnjudgedAsync());
    }

    [Fact]
    public async Task FR05_ARuleStatementOf300Characters_IsValid_And301IsNot()
    {
        await WriteAsync(S1, 10, File, "console.log(a);", T0);
        await MessageAsync(S1, 20, "no", T0.AddMinutes(1));
        var ok = $$"""{"isCorrection":true,"ruleStatement":"{{new string('r', 300)}}","confidence":0.9}""";
        var tooLong = $$"""{"isCorrection":true,"ruleStatement":"{{new string('r', 301)}}","confidence":0.9}""";
        llm.Reply(tooLong).Reply(ok);

        await Detector().DetectAsync(Token);

        Assert.Equal(new string('r', 300), Assert.Single(await ChatCorrectionsAsync()).RuleStatement);
    }

    // SPEC.md §9.1 item 1; DECISIONS P2-30 (d), (e): dropped messages cost no call and are judged.
    [Fact]
    public async Task FR05_ThePreFilter_DropsMessagesWithNoCall_AndJudgesThem()
    {
        await MessageAsync(S1, 5, "please add logging", T0);
        await WriteAsync(S1, 10, File, "console.log(a);", T0);
        await MessageAsync(S1, 20, "thanks!", T0.AddMinutes(1));
        await MessageAsync(S1, 30, "/clear", T0.AddMinutes(2));
        await MessageAsync(S1, 40, new string('p', 4001), T0.AddMinutes(3));
        await WriteAsync(S1, 50, "notes.txt", "todo", T0.AddMinutes(4));
        await MessageAsync(S1, 60, "no, write it as a list", T0.AddMinutes(5));
        await MessageAsync(S2, 70, "no, use the logger", T0.AddMinutes(6));

        var found = await Detector().DetectAsync(Token);

        Assert.Equal(0, found.Value);
        Assert.Empty(llm.Requests);
        Assert.Empty(await UnjudgedAsync());
    }

    [Fact]
    public async Task FR05_AJudgedMessage_IsNeverSentAgain()
    {
        await WriteAsync(S1, 10, File, "console.log(a);", T0);
        await MessageAsync(S1, 20, "no, use the logger", T0.AddMinutes(1));
        llm.Reply(No);
        await Detector().DetectAsync(Token);

        var again = await Detector().DetectAsync(Token);

        Assert.Equal(0, again.Value);
        Assert.Single(llm.Requests);
    }

    [Fact]
    public async Task FR05_ASecondRun_AfterAYes_StoresNothingNew_AndSendsNoRequest()
    {
        await WriteAsync(S1, 10, File, "console.log(a);", T0);
        await MessageAsync(S1, 20, "no, use the logger", T0.AddMinutes(1));
        llm.Reply(Yes);
        Assert.Equal(1, (await Detector().DetectAsync(Token)).Value);

        var again = await Detector().DetectAsync(Token);

        Assert.Equal(0, again.Value);
        Assert.Single(llm.Requests);
        Assert.Single(await ChatCorrectionsAsync());
    }

    // The window between storing a correction and marking its message judged: when the mark is lost, the next run asks
    // again (answered from the result cache, no request) and the (source, evidence_ref) key keeps one row.
    [Fact]
    public async Task FR05_AMessageStoredButNotMarked_IsAskedAgainFromTheCache_AndStoresNoDuplicate()
    {
        await WriteAsync(S1, 10, File, "console.log(a);", T0);
        await MessageAsync(S1, 20, "no, use the logger", T0.AddMinutes(1));
        llm.Reply(Yes);
        await Detector().DetectAsync(Token);
        await database.RowsAsync("UPDATE events SET chat_scanned_at = NULL WHERE kind = 'user_msg' RETURNING 'x';");

        var again = await Detector().DetectAsync(Token);

        Assert.Equal(0, again.Value);
        Assert.Single(llm.Requests);
        Assert.Single(await ChatCorrectionsAsync());
        Assert.Empty(await UnjudgedAsync());
    }

    [Fact]
    public async Task FR05_AMessageWithNoEarlierAiEdit_MakesNoCall_AndIsJudged()
    {
        await MessageAsync(S1, 10, "no, use the logger", T0);
        await WriteAsync(S1, 20, File, "console.log(a);", T0.AddMinutes(1));

        var found = await Detector().DetectAsync(Token);

        Assert.Equal(0, found.Value);
        Assert.Empty(llm.Requests);
        Assert.Empty(await UnjudgedAsync());
    }

    // DECISIONS P2-30 (d): a file with no ast-grep language could never become a rule.
    [Theory]
    [InlineData("notes.txt")]
    [InlineData("Makefile")]
    [InlineData("src/data.csv")]
    public async Task FR05_AMessageWhoseEditHasNoAstGrepLanguage_MakesNoCall_AndIsJudged(string file)
    {
        await WriteAsync(S1, 10, file, "console.log(a);", T0);
        await MessageAsync(S1, 20, "no, use the logger", T0.AddMinutes(1));

        var found = await Detector().DetectAsync(Token);

        Assert.Equal(0, found.Value);
        Assert.Empty(llm.Requests);
        Assert.Empty(await UnjudgedAsync());
    }

    // DECISIONS P2-30 (c): only edits of the same file can change the region; one of another file in between is skipped,
    // even when its replaced text occurs in the region.
    [Fact]
    public async Task FR05_AnEditToAnotherFileInBetween_IsIgnored_WhenFindingAfter()
    {
        await WriteAsync(S1, 10, File, "console.log(a);", T0);
        await MessageAsync(S1, 20, "no, use the logger", T0.AddMinutes(1));
        await EditAsync(S1, 30, "src/other.ts", "console.log(a);", "other();", T0.AddMinutes(2));
        await WriteAsync(S1, 40, "src/third.ts", "third();", T0.AddMinutes(3));
        await EditAsync(S1, 50, File, "console.log(a);", "logger.info(a);", T0.AddMinutes(4));
        llm.Reply(Yes);

        await Detector().DetectAsync(Token);

        Assert.Equal("logger.info(a);", Assert.Single(await ChatCorrectionsAsync()).After);
    }

    // DECISIONS P2-30 (c): after is the region's text after the first later edit to it; none means NULL.
    [Fact]
    public async Task FR05_WithNoLaterEditToTheRegion_AfterIsNull()
    {
        await WriteAsync(S1, 10, File, "console.log(a);", T0);
        await MessageAsync(S1, 20, "no, use the logger", T0.AddMinutes(1));
        await EditAsync(S1, 30, File, "something else", "x", T0.AddMinutes(2));
        await WriteAsync(S1, 40, "src/other.ts", "logger.info(a);", T0.AddMinutes(3));
        await EditAsync(S1, 50, File, "", "inserted", T0.AddMinutes(4));
        llm.Reply(Yes);

        await Detector().DetectAsync(Token);

        Assert.Null(Assert.Single(await ChatCorrectionsAsync()).After);
    }

    [Fact]
    public async Task FR05_ALaterWriteOfTheFile_IsTheAfter()
    {
        await EditAsync(S1, 10, File, "old", "console.log(a);", T0);
        await MessageAsync(S1, 20, "no, use the logger", T0.AddMinutes(1));
        await WriteAsync(S1, 30, File, "whole\r\nfile", T0.AddMinutes(2));
        llm.Reply(Yes);

        await Detector().DetectAsync(Token);

        Assert.Equal("whole\nfile", Assert.Single(await ChatCorrectionsAsync()).After);
    }

    [Fact]
    public async Task FR05_ALaterReplaceAllEdit_ChangesEveryOccurrence_AndAPlainEditOnlyTheFirst()
    {
        await WriteAsync(S1, 10, File, "var a;\nvar b;", T0);
        await MessageAsync(S1, 20, "never use var", T0.AddMinutes(1));
        await EditAsync(S1, 30, File, "var", "let", T0.AddMinutes(2), replaceAll: true);
        await WriteAsync(S1, 40, "src/b.ts", "var c;\nvar d;", T0.AddMinutes(3));
        await MessageAsync(S1, 50, "never use var!!", T0.AddMinutes(4));
        await EditAsync(S1, 60, "src/b.ts", "var", "const", T0.AddMinutes(5));
        llm.Reply(Yes).Reply(Yes);

        await Detector().DetectAsync(Token);

        Assert.Equal(["let a;\nlet b;", "const c;\nvar d;"], (await ChatCorrectionsAsync()).Select(c => c.After));
    }

    // DECISIONS P2-30 (f): a timeout stops the run and leaves the message unjudged; what was stored stays.
    [Fact]
    public async Task FR05_ATimeout_StopsTheRun_AndLeavesTheMessageUnjudged()
    {
        await WriteAsync(S1, 10, File, "console.log(a);", T0);
        await MessageAsync(S1, 20, "no, use the logger", T0.AddMinutes(1));
        await MessageAsync(S1, 30, "and never use var", T0.AddMinutes(2));
        llm.Reply(Yes).Throw(new TaskCanceledException("timed out", new TimeoutException()));

        var result = await Detector().DetectAsync(Token);

        Assert.Equal(ErrorCode.Timeout, result.Error.Code);
        Assert.Single(await ChatCorrectionsAsync());
        Assert.Equal(["30"], await UnjudgedAsync());
    }

    [Fact]
    public async Task FR05_AFailedRequest_StopsTheRun_AndLeavesTheMessageUnjudged()
    {
        await WriteAsync(S1, 10, File, "console.log(a);", T0);
        await MessageAsync(S1, 20, "no, use the logger", T0.AddMinutes(1));
        llm.Throw(new HttpRequestException("refused"));

        var result = await Detector().DetectAsync(Token);

        Assert.Equal(ErrorCode.LlmRequestFailed, result.Error.Code);
        Assert.Equal(["20"], await UnjudgedAsync());
    }

    // R-LLM-6; DECISIONS P2-30 (f): a used-up budget is a clean stop that resumes next time.
    [Fact]
    public async Task FR05_AUsedUpBudget_StopsTheRun_KeepsWhatWasStored_AndResumesNextTime()
    {
        await WriteAsync(S1, 10, File, "console.log(a);", T0);
        await MessageAsync(S1, 20, "no, use the logger", T0.AddMinutes(1));
        await MessageAsync(S1, 30, "and never use var", T0.AddMinutes(2));
        budget = new LlmCallBudget(1);
        llm.Reply(Yes);

        var result = await Detector().DetectAsync(Token);

        Assert.Equal(ErrorCode.LlmBudgetUsedUp, result.Error.Code);
        Assert.Single(await ChatCorrectionsAsync());
        Assert.Equal(["30"], await UnjudgedAsync());

        budget = new LlmCallBudget(1);
        llm.Reply(No);
        Assert.Equal(0, (await Detector().DetectAsync(Token)).Value);
        Assert.Empty(await UnjudgedAsync());
    }

    // SPEC.md §9: with provider none the client sends nothing and answers nothing; no correction comes of it.
    [Fact]
    public async Task FR05_WithProviderNone_NoCorrectionIsStored()
    {
        await WriteAsync(S1, 10, File, "console.log(a);", T0);
        await MessageAsync(S1, 20, "no, use the logger", T0.AddMinutes(1));

        var result = await Detector(client: new NoLlmChatClient()).DetectAsync(Token);

        Assert.True(result.IsSuccess);
        Assert.Empty(await ChatCorrectionsAsync());
    }

    // R-SEC-4; FR-15: a secret that reached the database unredacted is redacted again before it is sent.
    [Fact]
    public async Task FR05_TheRequest_CarriesNoUnredactedSecret()
    {
        const string Key = "sk-ant-api03-abcdefghijklmnopqrstuvwxyz0123456789ABCDEFGHIJ";
        await WriteAsync(S1, 10, File, $"const key = \"{Key}\";", T0);
        await database.RowsAsync(
            $"UPDATE ai_edits SET after_text = 'const key = \"{Key}\";' RETURNING 'x';");
        await MessageAsync(S1, 20, "no", T0.AddMinutes(1));
        await database.RowsAsync(
            $"UPDATE events SET payload_json = json_object('text', 'no, read {Key} from the env') WHERE kind = 'user_msg' RETURNING 'x';");
        llm.Reply(No);

        await Detector().DetectAsync(Token);

        var sent = Assert.Single(llm.Requests).Messages[1].Text;
        Assert.DoesNotContain(Key, sent, StringComparison.Ordinal);
        Assert.Contains("[REDACTED:anthropic-key]", sent, StringComparison.Ordinal);
    }

    // R-SEC-1, R-SEC-3; FR-15: the edit's text is redacted before it is cut, so a secret across the 4,000-character cut
    // is replaced whole and no prefix of it (too short for its pattern once cut) reaches the request.
    [Fact]
    public async Task FR15_ASecretAcrossTheCut_IsRedactedWhole_AndNoFragmentIsSent()
    {
        const string Secret = "ghp_ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";
        var written = new string('x', SnippetCut.MaxCharacters - 11) + " " + Secret;
        await WriteAsync(S1, 10, File, "x", T0);
        await database.RowsAsync($"UPDATE ai_edits SET after_text = '{written}' RETURNING 'x';");
        await MessageAsync(S1, 20, "no", T0.AddMinutes(1));
        llm.Reply(No);

        await Detector().DetectAsync(Token);

        var sent = Assert.Single(llm.Requests).Messages[1].Text;
        Assert.DoesNotContain("ghp_", sent, StringComparison.Ordinal);
        Assert.DoesNotContain("ABCDEF", sent, StringComparison.Ordinal);
        Assert.Contains("[REDACTED:", sent, StringComparison.Ordinal);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private ChatCorrectionDetector Detector(int maxCorrectionLines = 40, IChatClient? client = null)
    {
        var tier = new LlmTierClient(SmallModel, new BudgetedChatClient(client ?? llm, budget));
        var runner = new LlmCallRunner(
            new LlmClients(tier, new LlmTierClient("strong-model", tier.Client), SendsEffort: true),
            PromptLoader.ForTenet(), database.Results, database.Usage, database.Redactor, database.Clock);
        return new ChatCorrectionDetector(
            events, corrections, runner, database.Redactor, database.Clock, maxCorrectionLines,
            NullLogger<ChatCorrectionDetector>.Instance);
    }

    private Task<IReadOnlyList<string>> UnjudgedAsync() =>
        database.RowsAsync("SELECT CAST(line_offset AS TEXT) FROM events WHERE kind = 'user_msg' AND chat_scanned_at IS NULL ORDER BY line_offset;");

    private async Task<IReadOnlyList<Correction>> ChatCorrectionsAsync()
    {
        var keys = await database.RowsAsync("SELECT evidence_ref FROM corrections WHERE source = 'chat' ORDER BY id;");
        var found = new List<Correction>();
        foreach (var key in keys)
        {
            var parts = key.Split(':');
            found.Add((await corrections.GetAsync(EvidenceRef.ForChat(parts[0], long.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture), int.Parse(parts[2], System.Globalization.CultureInfo.InvariantCulture)), Token)).Value!);
        }

        return found;
    }

    private async Task MessageAsync(string session, long lineOffset, string text, DateTimeOffset at) =>
        Assert.True((await events.AddAsync(
            new NewEvent(session, lineOffset, 0, at, EventKind.UserMessage, null,
                database.Redactor.Redact(System.Text.Json.JsonSerializer.Serialize(new Dictionary<string, string> { ["text"] = text }, TestJsonContext.Default.DictionaryStringString))),
            Token)).Value);

    private Task WriteAsync(string session, long lineOffset, string file, string written, DateTimeOffset at, string model = "m") =>
        AddEditAsync(session, lineOffset, file, null, written, replaceAll: false, at, model);

    private Task EditAsync(
        string session, long lineOffset, string file, string replaced, string written, DateTimeOffset at, bool replaceAll = false) =>
        AddEditAsync(session, lineOffset, file, replaced, written, replaceAll, at, "m");

    // The edit event's payload as capture writes it (ARCHITECTURE.md §5), and the AI edit with the same key.
    private async Task AddEditAsync(
        string session, long lineOffset, string file, string? replaced, string written, bool replaceAll, DateTimeOffset at, string model)
    {
        var payload = new Dictionary<string, string?>
        {
            ["model"] = model,
            ["tool"] = replaced is null ? "Write" : "Edit",
            ["file"] = file,
            ["replaced"] = replaced,
            ["written"] = written,
        };
        var json = System.Text.Json.JsonSerializer.Serialize(payload, TestJsonContext.Default.DictionaryStringString)
            .TrimEnd('}') + (replaceAll ? ",\"replace_all\":true}" : ",\"replace_all\":false}");
        Assert.True((await events.AddAsync(
            new NewEvent(session, lineOffset, 0, at, EventKind.Edit, database.Redactor.Redact(file), database.Redactor.Redact(json)), Token)).Value);
        Assert.True((await aiEdits.AddAsync(
            new NewAiEdit(session, lineOffset, 0, database.Redactor.Redact(model), database.Redactor.Redact(file), null,
                database.Redactor.Redact(written), at, AiEditSource.Live),
            Token)).Value);
    }
}

[System.Text.Json.Serialization.JsonSerializable(typeof(Dictionary<string, string?>))]
internal sealed partial class TestJsonContext : System.Text.Json.Serialization.JsonSerializerContext;
