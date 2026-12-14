using Microsoft.Extensions.AI;
using Tenet.Agent.Generation;
using Tenet.Agent.Llm;
using Tenet.Agent.Tests.Llm;
using Tenet.Checks.RuleFiles;
using Tenet.Core.Domain;
using Tenet.Core.Generation;
using Tenet.Core.Redaction;
using Tenet.Core.Results;

namespace Tenet.Agent.Tests.Generation;

// SPEC.md §7.17 step 2, §9 (C6 row) and DECISIONS P3-11 (d), (o): C6 gets the statement and the developer's examples,
// each in its own data section, and returns the language, the globs and up to five invalid and five valid examples;
// the developer's examples are kept as they are. A scripted fake LLM (R-TEST-4), the real rule-field parser (SPEC.md §5.3)
// and a real temp-file database.
public sealed class LlmRuleExampleWriterTests : IAsyncLifetime
{
    private const string Statement = "Route files must not call the database directly.";
    private const int MaxLines = 5;

    private AgentTestDatabase database = null!;
    private ScriptedChatClient llm = null!;
    private ScriptedChatClient smallTier = null!;

    public async ValueTask InitializeAsync()
    {
        database = await AgentTestDatabase.CreateAsync();
        llm = new ScriptedChatClient();
        smallTier = new ScriptedChatClient();
    }

    public ValueTask DisposeAsync()
    {
        database.Dispose();
        return ValueTask.CompletedTask;
    }

    // SPEC.md §7.17 step 2: the model's examples follow the developer's within each kind, with their sources.
    [Fact]
    public async Task FR22_TheExamples_KeepTheDevelopersOnes_AndAddTheModels()
    {
        llm.Reply(C6Answer(invalid: ["db.exec(2);"], valid: ["orders.list();"]));

        var written = await Writer().WriteAsync(Request(bad: "db.query(1);"), Token);

        Assert.Equal("typescript", written.Value.Language);
        Assert.Equal(["src/routes/**/*.ts"], written.Value.Files.Select(file => file.Value));
        Assert.Equal(
            [
                (CandidateExampleKind.Invalid, "db.query(1);", CandidateExampleSource.Developer),
                (CandidateExampleKind.Invalid, "db.exec(2);", CandidateExampleSource.Llm),
                (CandidateExampleKind.Valid, "orders.list();", CandidateExampleSource.Llm),
            ],
            written.Value.Examples.Select(example => (example.Kind, example.Code.Value, example.Source)));
    }

    // SPEC.md §9 (C6 row), DECISIONS P3-11 (d), (o): the sections statement, developer_invalid and developer_valid;
    // strong tier, effort medium, 2,048 tokens, no tools.
    [Fact]
    public async Task FR22_TheC6Request_HoldsTheStatementAndTheDevelopersExamples_AtMediumEffort()
    {
        llm.Reply(C6Answer(invalid: ["db.exec(2);"], valid: []));

        await Writer().WriteAsync(Request(bad: "db.query(1);", good: "orders.list();"), Token);

        var (messages, options) = Assert.Single(llm.Requests);
        Assert.Equal(PromptLoader.ForTenet().Load("C6").Text, messages[0].Text);
        Assert.Equal(
            "<data label=\"statement\">\n" + Statement + "\n</data>\n\n"
            + "<data label=\"developer_invalid\">\ndb.query(1);\n</data>\n\n"
            + "<data label=\"developer_valid\">\norders.list();\n</data>",
            messages[1].Text);
        Assert.NotNull(options);
        Assert.True(options.Tools is null || options.Tools.Count == 0);
        Assert.Equal(2048, options.MaxOutputTokens);
        Assert.Equal(ReasoningEffort.Medium, options.Reasoning?.Effort);
        Assert.Empty(smallTier.Requests);
    }

    // DECISIONS P3-11 (d): without the developer's examples the model must give at least one of each kind.
    [Fact]
    public async Task FR22_AnAnswerWithoutAValidExample_IsInvalid_WhenTheDeveloperGaveNone()
    {
        llm.Reply(C6Answer(invalid: ["db.query(1);"], valid: [])).Reply(C6Answer(invalid: ["db.query(1);"], valid: ["orders.list();"]));

        var written = await Writer().WriteAsync(Request(), Token);

        Assert.True(written.IsSuccess);
        Assert.Equal(2, llm.Requests.Count);
    }

    // DECISIONS P3-11 (d): an example the developer gave of one kind lets the model give none of that kind; without it,
    // none of that kind is invalid.
    [Theory]
    [InlineData(1, 0, true)]
    [InlineData(0, 0, false)]
    [InlineData(0, 1, false)]
    public void FR22_C6_MayGiveNoExampleOfAKind_OnlyWhenTheDeveloperGaveOne(int developerInvalid, int developerValid, bool valid)
    {
        var output = new C6Output("typescript", ["src/**/*.ts"], [], ["orders.list();"]);

        Assert.Equal(valid, C6Call.IsValid(output, developerInvalid, developerValid, MaxLines, new CandidateRuleParser(), database.Redactor));
    }

    public static TheoryData<string> InvalidAnswers() => new()
    {
        C6Answer(language: "cobol"),
        C6Answer(glob: "/etc/passwd"),
        C6Answer(glob: "../x.ts"),
        C6Answer(invalid: ["a", "b", "c", "d", "e", "f"]),
        C6Answer(valid: ["  "]),
        C6Answer(invalid: ["1\n2\n3\n4\n5\n6"]),
        C6Answer(valid: [new string('x', 4001)]),
        "{\"Language\":\"typescript\",\"FilesGlobs\":[\"src/**/*.ts\"],\"Invalid\":[\"db.query(1);\"]}",
        "{\"Language\":\"typescript\",\"FilesGlobs\":[],\"Invalid\":[\"db.query(1);\"],\"Valid\":[\"ok();\"]}",
    };

    // R-LLM-2, DECISIONS P3-11 (d): an output that breaks a limit is retried at most twice, then refused.
    [Theory]
    [MemberData(nameof(InvalidAnswers))]
    public async Task FR22_AnInvalidAnswer_IsRetriedTwice_ThenRefused(string answer)
    {
        llm.Reply(answer).Reply(answer).Reply(answer);

        var written = await Writer().WriteAsync(Request(), Token);

        Assert.Equal(ErrorCode.LlmRefused, written.Error.Code);
        Assert.Equal(3, llm.Requests.Count);
    }

    // R-LLM-6: a used-up budget is returned as such.
    [Fact]
    public async Task FR22_AUsedUpBudget_IsReturned()
    {
        var written = await Writer(budget: 0).WriteAsync(Request(), Token);

        Assert.Equal(ErrorCode.LlmBudgetUsedUp, written.Error.Code);
        Assert.Empty(llm.Requests);
    }

    // R-SEC-1: a secret the model writes into an example is redacted before it is returned.
    [Fact]
    public async Task FR22_ASecretInTheModelsExample_IsRedacted()
    {
        const string Key = "sk-ant-api03-AbCdEfGhIjKlMnOpQrStUvWxYz0123456789AbCdEfGhIjKlMnOpQrStUvWx-0123456789AB";
        llm.Reply(C6Answer(valid: ["const key = '" + Key + "';"]));

        var written = await Writer().WriteAsync(Request(), Token);

        Assert.DoesNotContain(Key, written.Value.Examples[1].Code.Value, StringComparison.Ordinal);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static string C6Answer(
        string language = "typescript", string glob = "src/routes/**/*.ts", string[]? invalid = null, string[]? valid = null) =>
        "{\"Language\":\"" + language + "\",\"FilesGlobs\":[\"" + glob + "\"],"
        + "\"Invalid\":[" + Strings(invalid ?? ["db.query(1);"]) + "],\"Valid\":[" + Strings(valid ?? ["orders.list();"]) + "]}";

    private static string Strings(string[] values) =>
        string.Join(',', values.Select(value => System.Text.Json.JsonSerializer.Serialize(value, TestJson.Default.String)));

    private WordsRuleRequest Request(string? bad = null, string? good = null) =>
        new(Redact(Statement), bad is null ? null : Redact(bad), good is null ? null : Redact(good));

    private Redacted<string> Redact(string text) => database.Redactor.Redact(text);

    private LlmRuleExampleWriter Writer(int budget = 50)
    {
        var tier = new LlmTierClient("strong-model", new BudgetedChatClient(llm, new LlmCallBudget(budget)));
        var runner = new LlmCallRunner(
            new LlmClients(new LlmTierClient("small-model", smallTier), tier, SendsEffort: true),
            PromptLoader.ForTenet(), database.Results, database.Usage, database.Redactor, database.Clock);
        return new LlmRuleExampleWriter(runner, new CandidateRuleParser(), database.Redactor, MaxLines);
    }
}

[System.Text.Json.Serialization.JsonSerializable(typeof(string))]
internal sealed partial class TestJson : System.Text.Json.Serialization.JsonSerializerContext;
