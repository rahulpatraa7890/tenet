using Microsoft.Extensions.AI;
using Tenet.Agent.Backtests;
using Tenet.Agent.Llm;
using Tenet.Agent.Tests.Llm;
using Tenet.Core.Backtests;
using Tenet.Core.Repository;
using Tenet.Core.Results;

namespace Tenet.Agent.Tests.Backtests;

// SPEC.md §7.6 and §9 (C5; DECISIONS P3-6 (h), (o)): the judge labels the first 5 current hits with the small model,
// shown the rule summary and the hit's line ±5 lines; labels never change the counts. A scripted fake LLM and a real
// temp-file database (R-TEST-4).
public sealed class LlmBacktestJudgeTests : IAsyncLifetime
{
    private const string Root = "/repo";
    private const string Summary = "Do not call console.log in src.";
    private const string Real = """{"likelyReal": true, "reason": "A debug log left in production code."}""";

    private AgentTestDatabase database = null!;
    private ScriptedChatClient llm = null!;
    private LlmCallBudget budget = null!;
    private FakeFiles files = null!;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        database = await AgentTestDatabase.CreateAsync();
        llm = new ScriptedChatClient();
        budget = new LlmCallBudget(50);
        files = new FakeFiles();
    }

    public ValueTask DisposeAsync()
    {
        database.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task FR08_TheFirstFiveCurrentHits_AreLabelled_AndTheCountsDoNotChange()
    {
        var evidence = Evidence(7);
        for (var i = 0; i < 5; i++)
        {
            llm.Reply(i == 1 ? """{"likelyReal": false, "reason": "It is a test helper."}""" : Real);
        }

        var labelled = await LabelAsync(evidence);

        Assert.Equal(5, llm.Requests.Count);
        Assert.Equal(new HitLabel(true, "A debug log left in production code."), labelled.CurrentHits[0].Label);
        Assert.Equal(new HitLabel(false, "It is a test helper."), labelled.CurrentHits[1].Label);
        Assert.All(labelled.CurrentHits.Take(5), hit => Assert.NotNull(hit.Label));
        Assert.All(labelled.CurrentHits.Skip(5), hit => Assert.Null(hit.Label));
        Assert.Equal(evidence with { CurrentHits = labelled.CurrentHits }, labelled);
        Assert.Equal(evidence.CurrentHits.Select(hit => (hit.File, hit.Line)), labelled.CurrentHits.Select(hit => (hit.File, hit.Line)));
    }

    // R-SEC-4, R-SEC-8, REQUIREMENTS §5 privacy (c): the request holds the summary and the hit's line ±5 lines, redacted,
    // in data sections; no file path, no other line, no tools (R-SEC-13); small tier, low effort, at most 256 tokens.
    [Fact]
    public async Task FR08_TheRequest_HoldsOnlyTheSummaryAndTheRedactedSnippet()
    {
        const string Secret = "ghp_0123456789abcdefghijklmnopqrstuvwxyz";
        files.Add("src/secret-name.ts", string.Join('\n', Enumerable.Range(1, 20).Select(line => line == 12 ? $"const t = \"{Secret}\";" : $"line{line}();")));
        llm.Reply(Real);

        await LabelAsync(Evidence(("src/secret-name.ts", 10)));

        var (messages, options) = Assert.Single(llm.Requests);
        var data = messages[^1].Text;
        Assert.Contains(Summary, data, StringComparison.Ordinal);
        Assert.Contains("line5();", data, StringComparison.Ordinal);
        Assert.Contains("line15();", data, StringComparison.Ordinal);
        Assert.DoesNotContain("line4();", data, StringComparison.Ordinal);
        Assert.DoesNotContain("line16();", data, StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, data, StringComparison.Ordinal);
        Assert.DoesNotContain("secret-name", string.Concat(messages.Select(message => message.Text)), StringComparison.Ordinal);
        Assert.Contains("<data label=\"summary\">", data, StringComparison.Ordinal);
        Assert.Contains("<data label=\"snippet\">", data, StringComparison.Ordinal);
        Assert.Null(options!.Tools);
        Assert.Equal(256, options.MaxOutputTokens);
        Assert.Equal(ReasoningEffort.Low, options.Reasoning?.Effort);
    }

    // Never a whole file: a snippet of very long lines is cut to 4,000 characters (REQUIREMENTS §5 privacy).
    [Fact]
    public async Task FR08_ASnippetOfVeryLongLines_IsCut()
    {
        files.Add("src/min.ts", new string('x', 50_000));
        llm.Reply(Real);

        await LabelAsync(Evidence(("src/min.ts", 1)));

        Assert.InRange(llm.Requests[0].Messages[^1].Text.Length, 1, 4500);
    }

    // R-SEC-1: the snippet is redacted before it is cut, so a secret across the 4,000-character cut leaves no fragment.
    [Fact]
    public async Task FR08_ASecretAcrossTheCut_IsRedactedWhole()
    {
        const string Secret = "ghp_0123456789abcdefghijklmnopqrstuvwxyz";
        files.Add("src/long.ts", new string('x', 3990) + " " + Secret + "\n");
        llm.Reply(Real);

        await LabelAsync(Evidence(("src/long.ts", 1)));

        Assert.DoesNotContain("ghp_", llm.Requests[0].Messages[^1].Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR08_AnOutputInvalidThreeTimes_LeavesThatHitUnlabelled_AndLabellingGoesOn()
    {
        llm.Reply("not json").Reply("""{"likelyReal": true, "reason": ""}""").Reply("""{"likelyReal": true, "reason": "two\nlines"}""").Reply(Real);

        var labelled = await LabelAsync(Evidence(2));

        Assert.Null(labelled.CurrentHits[0].Label);
        Assert.NotNull(labelled.CurrentHits[1].Label);
        Assert.Equal(4, llm.Requests.Count);
    }

    [Fact]
    public async Task FR08_AReasonOver200Characters_IsInvalid()
    {
        var tooLong = "{\"likelyReal\": true, \"reason\": \"" + new string('r', 201) + "\"}";
        llm.Reply(tooLong).Reply(tooLong).Reply(tooLong);

        var labelled = await LabelAsync(Evidence(1));

        Assert.Null(labelled.CurrentHits[0].Label);
    }

    // R-LLM-6: a used-up budget stops labelling cleanly; the rest stay unlabelled.
    [Fact]
    public async Task FR08_AUsedUpBudget_StopsLabelling_AndIsNotAFailure()
    {
        budget = new LlmCallBudget(1);
        llm.Reply(Real);

        var labelled = await LabelAsync(Evidence(3));

        Assert.Single(llm.Requests);
        Assert.NotNull(labelled.CurrentHits[0].Label);
        Assert.Null(labelled.CurrentHits[1].Label);
        Assert.Null(labelled.CurrentHits[2].Label);
    }

    [Fact]
    public async Task FR08_ATimeout_IsReturnedAsTheFailure()
    {
        llm.Throw(new TimeoutException());

        var result = await Judge().LabelAsync(Evidence(2), Summary, Token);

        Assert.Equal(ErrorCode.Timeout, result.Error.Code);
        Assert.Single(llm.Requests);
    }

    [Fact]
    public async Task FR08_AFailedRequest_IsReturnedAsTheFailure()
    {
        llm.Throw(new HttpRequestException("no route"));

        var result = await Judge().LabelAsync(Evidence(1), Summary, Token);

        Assert.Equal(ErrorCode.LlmRequestFailed, result.Error.Code);
    }

    // A file that cannot be read (gone, a link, too large) leaves its hit unlabelled; nothing is sent for it.
    [Fact]
    public async Task FR08_AHitWhoseFileCannotBeRead_IsLeftUnlabelled_WithNoRequest()
    {
        var evidence = Evidence(2);
        files.Remove(evidence.CurrentHits[0].File);
        files.Refuse(evidence.CurrentHits[1].File);

        var labelled = await LabelAsync(evidence);

        Assert.Empty(llm.Requests);
        Assert.All(labelled.CurrentHits, hit => Assert.Null(hit.Label));
    }

    // R-PAT-10: with provider none nothing is sent and nothing is labelled (learn reports learning off before this).
    [Fact]
    public async Task FR08_WithTheNullObjectClient_NothingIsLabelled()
    {
        var labelled = await LabelAsync(Evidence(2), new NoLlmChatClient());

        Assert.All(labelled.CurrentHits, hit => Assert.Null(hit.Label));
    }

    [Fact]
    public async Task FR08_TheSameSnippetAndSummary_AreAnsweredFromTheCache()
    {
        var evidence = Evidence(1);
        llm.Reply(Real);

        await LabelAsync(evidence);
        var again = await LabelAsync(evidence);

        Assert.Single(llm.Requests);
        Assert.NotNull(again.CurrentHits[0].Label);
    }

    private async Task<BacktestEvidence> LabelAsync(BacktestEvidence evidence, IChatClient? client = null)
    {
        var result = await Judge(client).LabelAsync(evidence, Summary, Token);
        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.Message);
        return result.Value;
    }

    private LlmBacktestJudge Judge(IChatClient? client = null)
    {
        var tier = new LlmTierClient("small-model", new BudgetedChatClient(client ?? llm, budget));
        var runner = new LlmCallRunner(
            new LlmClients(tier, new LlmTierClient("strong-model", tier.Client), SendsEffort: true),
            PromptLoader.ForTenet(), database.Results, database.Usage, database.Redactor, database.Clock);
        return new LlmBacktestJudge(runner, files, Root, database.Redactor);
    }

    // Evidence whose current hits are line 1 of src/f<i>.ts, each file holding one console.log.
    private BacktestEvidence Evidence(int hits) =>
        Evidence([.. Enumerable.Range(0, hits).Select(i => ($"src/f{i}.ts", 1))]);

    private BacktestEvidence Evidence(params (string File, int Line)[] hits)
    {
        foreach (var (file, _) in hits)
        {
            files.TryAdd(file, $"console.log(\"{file}\");\n");
        }

        return BacktestEvidence.Create(
            new BacktestWindow(4, 200, false, 0, 0), [], [.. hits.Select(hit => new CurrentHit(hit.File, hit.Line, null))]);
    }

    private sealed class FakeFiles : IGuardedFiles
    {
        private readonly Dictionary<string, string> texts = new(StringComparer.Ordinal);
        private readonly HashSet<string> refused = new(StringComparer.Ordinal);

        public void Add(string path, string text) => texts[path] = text;

        public void TryAdd(string path, string text) => texts.TryAdd(path, text);

        public void Remove(string path) => texts.Remove(path);

        public void Refuse(string path) => refused.Add(path);

        public Result<string?> ReadText(string baseFolder, string path, int maxBytes)
        {
            Assert.Equal(Root, baseFolder);
            Assert.Equal(1024 * 1024, maxBytes);

            // The hit's repo-relative file is read at its full path under the repository root, as IGuardedFiles expects.
            Assert.StartsWith(Root + Path.DirectorySeparatorChar, path, StringComparison.Ordinal);
            path = path[(Root.Length + 1)..];
            return refused.Contains(path)
                ? Result<string?>.Failure(new Error(ErrorCode.PathIsLink, "a link"))
                : Result<string?>.Success(texts.GetValueOrDefault(path));
        }

        public Result WriteText(string baseFolder, string path, string text, bool executable) =>
            throw new InvalidOperationException("The judge never writes.");

        public Result CreateText(string baseFolder, string path, string text) =>
            throw new InvalidOperationException("The judge never writes.");
    }
}
