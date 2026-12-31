using System.Text.Json;
using Tenet.Core.Domain;
using Tenet.Core.Generation;
using Tenet.Core.Storage;

namespace Tenet.Agent.Tests.Generation;

// SPEC.md §7.19 step 2 for a rule stated in words (FR-24; DECISIONS W4-e): a fix C4 offers is validated like a learned
// rule's, except that the fixed code of each invalid example must equal, after normalising whitespace, a valid example of
// the candidate (any one of them: the examples are not pairs). A failed fix is retried within the attempts; after that
// the rule is kept without it and the reason is recorded. Fakes as in LlmRuleGeneratorTests: the fake fix applier
// replaces the rule's pattern text with the fix text.
public sealed partial class LlmWordsRuleGeneratorTests
{
    [Fact]
    public async Task FR24_AWordsFix_ThatTurnsEveryInvalidExampleIntoAValidOne_IsKeptWithTheRule()
    {
        llm.Reply(C3Answer()).Reply(C4Fix("db.", "orders."));

        var generated = await Generator().GenerateAsync(Redact(Statement), FixConfirmed(), Token);

        var rule = generated.Value.Rule!;
        Assert.Equal("orders.", rule.Candidate.Fix!.Value);
        Assert.Null(rule.Candidate.FixRejectedReason);
        Assert.Equal(["db.list();", "x = db.list();"], fixes.Snippets);
        Assert.Equal(2, engine.ParseChecks);
        Assert.Equal("typescript", conflicts.Language);
        Assert.Equal(["orders.list();", "x = orders.list();"], conflicts.Examples);
        Assert.Equal(2, llm.Requests.Count);
    }

    // "After normalising whitespace": every run of whitespace is one space and the ends are trimmed.
    [Fact]
    public async Task FR24_AWordsFix_IsComparedWithTheValidExamples_WithWhitespaceNormalised()
    {
        llm.Reply(C3Answer()).Reply(C4Fix("db.", "orders."));
        var confirmed = FixConfirmed() with
        {
            Examples =
            [
                Example(CandidateExampleKind.Invalid, "db.list();\n\n"),
                Example(CandidateExampleKind.Valid, "  orders.list();"),
            ],
        };

        var generated = await Generator().GenerateAsync(Redact(Statement), confirmed, Token);

        Assert.Equal("orders.", generated.Value.Rule!.Candidate.Fix!.Value);
    }

    // FR-24 acceptance for words: a fix whose result is no valid example is rejected, retried, and after the last attempt
    // the rule is kept without it, with the reason naming the invalid example by its label only.
    [Fact]
    public async Task FR24_AWordsFix_ThatGivesNoValidExample_IsRejected_AndTheRuleKeptWithoutIt()
    {
        llm.Reply(C3Answer()).Reply(C4Fix("db.", "repo.")).Reply(C4Fix("db.", "repo."));

        var generated = await Generator(maxAttempts: 2).GenerateAsync(Redact(Statement), FixConfirmed(), Token);

        var rule = generated.Value.Rule!;
        Assert.Null(rule.Candidate.Fix);
        Assert.Equal("The fix does not turn invalid_1 into a valid case.", rule.Candidate.FixRejectedReason!.Value);
        Assert.Equal("""{"pattern":"db."}""", rule.Candidate.CheckBody.Value);
        Assert.Equal(
            "Attempt 1 failed: The rule passed every check, but its fix was refused: The fix does not turn invalid_1 into a valid case.",
            Section(llm.Requests[2].Messages[1].Text!, "failure"));
        Assert.DoesNotContain("db.list();", rule.Candidate.FixRejectedReason.Value, StringComparison.Ordinal);
    }

    // The other checks of §7.19 step 2 hold for words too: the fixed code must not be hit by an approved rule.
    [Fact]
    public async Task FR24_AWordsFix_WhoseResultBreaksAnApprovedRule_IsRejected()
    {
        llm.Reply(C3Answer()).Reply(C4Fix("db.", "APPROVED."));
        var confirmed = FixConfirmed() with
        {
            Examples = [Example(CandidateExampleKind.Invalid, "db.list();"), Example(CandidateExampleKind.Valid, "APPROVED.list();")],
        };

        var generated = await Generator(maxAttempts: 1).GenerateAsync(Redact(Statement), confirmed, Token);

        Assert.Null(generated.Value.Rule!.Candidate.Fix);
        Assert.Equal("An approved rule matches invalid_1 after the fix.", generated.Value.Rule.Candidate.FixRejectedReason!.Value);
    }

    private static string C4Fix(string pattern, string fix) =>
        "{\"RuleObject\":\"pattern: " + pattern + "\",\"Fix\":\"" + JsonEncodedText.Encode(fix) + "\"}";

    private NewCandidateExample Example(CandidateExampleKind kind, string code) =>
        new(kind, Redact(code), CandidateExampleSource.Llm);

    private WordsExamples FixConfirmed() => new(
        "typescript",
        [Redact("src/routes/**/*.ts")],
        [
            Example(CandidateExampleKind.Invalid, "db.list();"),
            Example(CandidateExampleKind.Invalid, "x = db.list();"),
            Example(CandidateExampleKind.Valid, "orders.list();"),
            Example(CandidateExampleKind.Valid, "x = orders.list();"),
        ]);
}
