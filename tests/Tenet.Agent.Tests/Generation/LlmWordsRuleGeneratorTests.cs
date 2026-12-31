using Microsoft.Extensions.AI;
using Tenet.Agent.Generation;
using Tenet.Agent.Llm;
using Tenet.Agent.Tests.Llm;
using Tenet.Core.Domain;
using Tenet.Core.Generation;
using Tenet.Core.Redaction;
using Tenet.Core.Results;
using Tenet.Core.Storage;

namespace Tenet.Agent.Tests.Generation;

// SPEC.md §7.5, §7.17 step 4, §9 (C3, C4 rows) and DECISIONS P3-11 (e), (f), (o): a rule from words runs the words
// variant of C3 on the statement and the confirmed examples, then C4 and the validation ladder on every confirmed
// example, with the same retries as a learned rule. C3's language and globs are ignored. A scripted fake LLM
// (R-TEST-4), the fake parser and engine of the learned generator's tests, and a real temp-file database.
public sealed partial class LlmWordsRuleGeneratorTests : IAsyncLifetime
{
    private const string Statement = "Route files must not call the database directly.";

    private AgentTestDatabase database = null!;
    private ScriptedChatClient llm = null!;
    private FakeCheckEngine engine = null!;
    private FakeFixApplier fixes = null!;
    private FakeConflictChecker conflicts = null!;

    public async ValueTask InitializeAsync()
    {
        database = await AgentTestDatabase.CreateAsync();
        llm = new ScriptedChatClient();
        engine = new FakeCheckEngine();
        fixes = new FakeFixApplier();
        conflicts = new FakeConflictChecker();
    }

    public ValueTask DisposeAsync()
    {
        database.Dispose();
        return ValueTask.CompletedTask;
    }

    // SPEC.md §7.17 step 4: C3's Id, Summary, Rationale and Message are used; Language and FilesGlobs are the confirmed
    // ones, so a C3 answer with another language is still valid.
    [Fact]
    public async Task FR22_TheGeneratedRule_TakesC3sTexts_AndTheConfirmedLanguageAndGlobs()
    {
        llm.Reply(C3Answer(language: "python", glob: "lib/**/*.py")).Reply(C4Answer("db."));

        var generated = await Generator().GenerateAsync(Redact(Statement), Confirmed(), Token);

        var rule = generated.Value.Rule;
        Assert.NotNull(rule);
        Assert.Null(generated.Value.Reason);
        Assert.Equal(("db-via-repository", "typescript", "Move the call into a repository."), (rule.Candidate.RuleId, rule.Candidate.Language, rule.Candidate.Message.Value));
        Assert.Equal(["src/routes/**/*.ts"], rule.Candidate.Files.Select(file => file.Value));
        Assert.Equal(["src/routes/**/*.ts"], rule.Check.Files);
        Assert.Equal("""{"pattern":"db."}""", rule.Candidate.CheckBody.Value);
    }

    // DECISIONS P3-11 (o): C3 gets the language, the statement and every confirmed example, numbered per kind; strong
    // tier, effort medium, 1,024 tokens, no tools.
    [Fact]
    public async Task FR22_TheC3Request_HoldsTheLanguage_TheStatement_AndEveryExample()
    {
        llm.Reply(C3Answer()).Reply(C4Answer("db."));

        await Generator().GenerateAsync(Redact(Statement), Confirmed(), Token);

        var (messages, options) = llm.Requests[0];
        Assert.Equal(PromptLoader.ForTenet().Load("C3").Text, messages[0].Text);
        Assert.Equal(
            "<data label=\"language\">\ntypescript\n</data>\n\n"
            + "<data label=\"statement\">\n" + Statement + "\n</data>\n\n"
            + "<data label=\"invalid_1\">\ndb.query(1);\n</data>\n\n"
            + "<data label=\"invalid_2\">\ndb.exec(2);\n</data>\n\n"
            + "<data label=\"valid_1\">\norders.list();\n</data>",
            messages[1].Text);
        AssertOptions(options, 1024, ReasoningEffort.Medium);
    }

    // DECISIONS P3-11 (o): C3.md and C4.md describe the sections of a rule from words as well as a cluster's.
    [Theory]
    [InlineData("C3")]
    [InlineData("C4")]
    public void FR22_ThePrompts_DescribeTheWordsSections(string callId)
    {
        var text = PromptLoader.ForTenet().Load(callId).Text;

        Assert.Contains("\"statement\"", text, StringComparison.Ordinal);
        Assert.Contains("\"invalid_n\"", text, StringComparison.Ordinal);
        Assert.Contains("\"valid_n\"", text, StringComparison.Ordinal);
    }

    // SPEC.md §9 (C4 row): C4 gets the same data, then C3's output with the confirmed globs.
    [Fact]
    public async Task FR22_TheC4Request_HoldsTheDataAndC3sOutput_WithTheConfirmedGlobs()
    {
        llm.Reply(C3Answer(glob: "lib/**/*.py")).Reply(C4Answer("db."));

        await Generator().GenerateAsync(Redact(Statement), Confirmed(), Token);

        var (messages, options) = llm.Requests[1];
        Assert.Equal(PromptLoader.ForTenet().Load("C4").Text, messages[0].Text);
        Assert.StartsWith(
            "<data label=\"language\">\ntypescript\n</data>\n\n"
            + "<data label=\"statement\">\n" + Statement + "\n</data>\n\n"
            + "<data label=\"invalid_1\">\ndb.query(1);\n</data>\n\n",
            messages[1].Text,
            StringComparison.Ordinal);
        Assert.Contains("<data label=\"files\">\nsrc/routes/**/*.ts\n</data>", messages[1].Text, StringComparison.Ordinal);
        Assert.DoesNotContain("lib/**/*.py", messages[1].Text, StringComparison.Ordinal);
        AssertOptions(options, 2048, ReasoningEffort.Medium);
    }

    // R-LLM-5: every confirmed example runs on its own, invalid ones first.
    [Fact]
    public async Task FR22_TheLadder_RunsEveryConfirmedExample()
    {
        llm.Reply(C3Answer()).Reply(C4Answer("db."));

        await Generator().GenerateAsync(Redact(Statement), Confirmed(), Token);

        Assert.Equal(["db.query(1);", "db.exec(2);", "orders.list();"], engine.Snippets);
    }

    // SPEC.md §7.5 step 3: a failed attempt is retried with Tenet's reason, which names the example by its label only.
    [Fact]
    public async Task FR22_AFailedAttempt_IsRetried_WithTheReasonNamingTheExampleLabel()
    {
        llm.Reply(C3Answer()).Reply(C4Answer("db.query")).Reply(C4Answer("db."));

        var generated = await Generator().GenerateAsync(Redact(Statement), Confirmed(), Token);

        Assert.NotNull(generated.Value.Rule);
        var failure = Section(llm.Requests[2].Messages[1].Text!, "failure");
        Assert.Contains("invalid_2", failure, StringComparison.Ordinal);
        Assert.DoesNotContain("db.exec(2);", failure, StringComparison.Ordinal);
        AssertOptions(llm.Requests[2].Options, 2048, ReasoningEffort.High);
    }

    // SPEC.md §7.5 step 4, §7.17: after the last failed attempt there is no rule, and the reason is returned.
    [Fact]
    public async Task FR22_AfterTheLastFailedAttempt_TheReasonIsReturned()
    {
        llm.Reply(C3Answer()).Reply(C4Answer("x1")).Reply(C4Answer("x2"));

        var generated = await Generator(maxAttempts: 2).GenerateAsync(Redact(Statement), Confirmed(), Token);

        Assert.Null(generated.Value.Rule);
        Assert.Equal("The rule does not match invalid_1, code it must match.", generated.Value.Reason);
        Assert.Equal(3, llm.Requests.Count);
    }

    // DECISIONS P3-11 (m): C3's output refused three times means no check, with a reason; nothing else is sent.
    [Fact]
    public async Task FR22_C3OutputRefusedThreeTimes_IsNoRule_WithAReason()
    {
        llm.Reply("{}").Reply("{}").Reply("{}");

        var generated = await Generator().GenerateAsync(Redact(Statement), Confirmed(), Token);

        Assert.Null(generated.Value.Rule);
        Assert.Contains("C3", generated.Value.Reason, StringComparison.Ordinal);
        Assert.Equal(3, llm.Requests.Count);
    }

    // R-LLM-6: a used-up budget stops generation as a failure the caller maps to a clean stop.
    [Fact]
    public async Task FR22_AUsedUpBudget_StopsGeneration()
    {
        llm.Reply(C3Answer());

        var generated = await Generator(budget: 1).GenerateAsync(Redact(Statement), Confirmed(), Token);

        Assert.Equal(ErrorCode.LlmBudgetUsedUp, generated.Error.Code);
    }

    // R-SEC-1, R-SEC-4: the generator takes only Redacted<T> examples, and an example redacted before it arrives is sent
    // to the model still redacted (the generator never re-reads or rebuilds the original text). The redaction itself is
    // tested where the text is first read (WordsRuleRequestReaderTests, LlmRuleExampleWriterTests).
    [Fact]
    public async Task FR22_ARedactedExample_IsSentRedacted()
    {
        const string Key = "sk-ant-api03-AbCdEfGhIjKlMnOpQrStUvWxYz0123456789AbCdEfGhIjKlMnOpQrStUvWx-0123456789AB";
        llm.Reply(C3Answer()).Reply(C4Answer("db."));
        var examples = Confirmed();
        var confirmed = examples with
        {
            Examples = [.. examples.Examples, new NewCandidateExample(CandidateExampleKind.Valid, Redact("const key = \"" + Key + "\";"), CandidateExampleSource.Developer)],
        };

        await Generator().GenerateAsync(Redact(Statement), confirmed, Token);

        Assert.All(llm.Requests, request => Assert.DoesNotContain(Key, request.Messages[1].Text, StringComparison.Ordinal));
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static void AssertOptions(ChatOptions? options, int maxTokens, ReasoningEffort effort)
    {
        Assert.NotNull(options);
        Assert.True(options.Tools is null || options.Tools.Count == 0);
        Assert.Equal(maxTokens, options.MaxOutputTokens);
        Assert.Equal(effort, options.Reasoning?.Effort);
    }

    private static string Section(string text, string label)
    {
        var start = "<data label=\"" + label + "\">\n";
        var from = text.IndexOf(start, StringComparison.Ordinal);
        Assert.True(from >= 0, "no section " + label);
        from += start.Length;
        return text[from..text.IndexOf("\n</data>", from, StringComparison.Ordinal)];
    }

    private static string C3Answer(string language = "typescript", string glob = "src/routes/**/*.ts") =>
        "{\"Id\":\"db-via-repository\",\"Summary\":\"Route files must not call the database directly.\","
        + "\"Rationale\":\"Keeps queries in one place.\",\"Language\":\"" + language + "\","
        + "\"FilesGlobs\":[\"" + glob + "\"],\"Message\":\"Move the call into a repository.\"}";

    private static string C4Answer(string pattern) => "{\"RuleObject\":\"pattern: " + pattern + "\"}";

    private WordsExamples Confirmed() => new(
        "typescript",
        [Redact("src/routes/**/*.ts")],
        [
            new NewCandidateExample(CandidateExampleKind.Invalid, Redact("db.query(1);"), CandidateExampleSource.Developer),
            new NewCandidateExample(CandidateExampleKind.Invalid, Redact("db.exec(2);"), CandidateExampleSource.Llm),
            new NewCandidateExample(CandidateExampleKind.Valid, Redact("orders.list();"), CandidateExampleSource.Llm),
        ]);

    private Redacted<string> Redact(string text) => database.Redactor.Redact(text);

    private LlmWordsRuleGenerator Generator(int maxAttempts = 3, int budget = 50)
    {
        var tier = new LlmTierClient("strong-model", new BudgetedChatClient(llm, new LlmCallBudget(budget)));
        var runner = new LlmCallRunner(
            new LlmClients(new LlmTierClient("small-model", tier.Client), tier, SendsEffort: true),
            PromptLoader.ForTenet(), database.Results, database.Usage, database.Redactor, database.Clock);
        var parser = new FakeCandidateRuleParser();
        return new LlmWordsRuleGenerator(
            runner,
            new RuleValidationLadder(parser, engine),
            new FixValidator(parser, fixes, engine, conflicts, database.Redactor),
            parser,
            database.Redactor,
            maxAttempts);
    }
}
