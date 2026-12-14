using Tenet.Agent.Review;
using Tenet.Cli.Review;
using Tenet.Core.Checks;
using Tenet.Core.Domain;

namespace Tenet.Cli.Tests.Review;

// SPEC.md §7.7 "Shown"; DECISIONS P3-9 (h), (s): every printed line is escaped as doctor does, and each example or
// correction shows at most 20 lines with the rest counted.
public sealed class ReviewTextTests
{
    private static readonly RuleCandidate Candidate = new(
        4, RuleCandidateOrigin.Learned, 7, "no-console", "Summary \u001b[2J here", "Why.", "typescript", ["src/**"], "ast-grep",
        """{"pattern":"console.log($$$)"}""", null, null, "Use the logger.", [], null, null, "{}", RuleCandidateStatus.Proposed);

    [Fact]
    public void FR09_CandidateText_IsEscaped()
    {
        var lines = ReviewText.Candidate(Review([Correction("console.log(‮1);", "logger.info(1);")]));

        Assert.Contains("summary:   Summary \\x1B[2J here", lines);
        Assert.Contains("    console.log(\\u{202E}1);", lines);
        Assert.All(lines, line => Assert.DoesNotContain(line, character => char.IsControl(character)));
    }

    [Fact]
    public void FR09_ACorrection_ShowsAtMost20Lines_AndCountsTheRest()
    {
        var before = string.Join('\n', Enumerable.Range(1, 25).Select(index => "line" + index));

        var lines = ReviewText.Candidate(Review([Correction(before, null)]));

        Assert.Contains("    line20", lines);
        Assert.DoesNotContain("    line21", lines);
        Assert.Contains("    ... 5 more line(s)", lines);
    }

    [Fact]
    public void FR09_UnreadableEvidence_AndConflicts_AreShown()
    {
        var lines = ReviewText.Candidate(Review([]) with { Conflicts = [new RuleConflict("other-rule", 0, 3)] });

        Assert.Contains("backtest:  the evidence is unreadable; this candidate cannot be approved", lines);
        Assert.Contains("conflict:  approved rule other-rule hits valid example 1 at line 3", lines);
    }

    [Fact]
    public void FR09_AnOutcome_ShowsItsMessage_ConflictsAndNotes_Escaped()
    {
        var lines = ReviewText.Outcome(new ReviewOutcome(
            ReviewOutcomeKind.Approved, "approved \u001b", [new RuleConflict("r", 1, 2)], ["AGENTS.md was not updated: \u0007"]));

        Assert.Equal(
            ["tenet review: approved \\x1B", "conflict:  approved rule r hits valid example 2 at line 2", "tenet review: note: AGENTS.md was not updated: \\x07"],
            lines);
    }

    private static CandidateReview Review(IReadOnlyList<Correction> corrections) =>
        new(Candidate, corrections, new CandidateExamples([], []), null, [], null);

    private static Correction Correction(string before, string? after) => new(
        1, CorrectionSource.SilentGit, "s", "m", "a1b2c3d4e5f60718293a4b5c6d7e8f9012345678", "src/a.ts", "typescript",
        DateTimeOffset.UnixEpoch, before, after, null, 7, "e");
}
