using System.Globalization;
using Tenet.Agent.Review;
using Tenet.Core.Checks;
using Tenet.Core.Domain;
using Tenet.Core.Text;

namespace Tenet.Cli.Review;

/// <summary>
/// The text <c>tenet review</c> prints (SPEC.md §7.7; DECISIONS P3-9 (h), (s)): one candidate with its rule, origin,
/// backtest evidence, corrections or examples and conflicts, and the outcome of a choice. Every example and correction
/// shows at most 20 lines, the rest counted. Candidate text comes from the repository's history and from a model, so every
/// line is escaped as <c>doctor</c> does (§7.14, R-SEC-9).
/// </summary>
internal static class ReviewText
{
    /// <summary>The most lines of one example or correction that are printed.</summary>
    public const int MaxLines = 20;

    private const int ShortSha = 12;

    /// <summary>The line that asks for a choice.</summary>
    public const string Prompt = "[a]pprove, [e]dit, [r]eject, [s]kip, [q]uit? ";

    /// <summary>The lines that show <paramref name="review"/>.</summary>
    public static IReadOnlyList<string> Candidate(CandidateReview review)
    {
        var candidate = review.Candidate;
        var lines = new List<string>
        {
            Text($"--- rule candidate {candidate.Id}: {candidate.RuleId} ---"),
            Text($"summary:   {candidate.Summary}"),
        };
        Block(lines, "rationale:", candidate.Rationale);
        lines.Add(Text($"language:  {candidate.Language}"));
        lines.Add(Text($"files:     {string.Join(", ", candidate.Files)}"));
        Block(lines, "check (ast-grep rule):", candidate.CheckBody);
        Block(lines, "message:", candidate.Message);
        lines.Add(Origin(candidate));
        lines.Add(Evidence(review));
        if (candidate.Origin == RuleCandidateOrigin.Learned)
        {
            Corrections(lines, review.Corrections);
        }
        else
        {
            Examples(lines, candidate.Examples);
        }

        Conflicts(lines, review.Conflicts, review.ConflictProblem);
        return lines;
    }

    /// <summary>The lines that report <paramref name="outcome"/>.</summary>
    public static IReadOnlyList<string> Outcome(ReviewOutcome outcome)
    {
        var lines = new List<string> { Text($"tenet review: {outcome.Message}") };
        if (outcome.Conflicts.Count > 0)
        {
            Conflicts(lines, outcome.Conflicts, null);
        }

        lines.AddRange(outcome.Notes.Select(note => Text($"tenet review: note: {note}")));
        return lines;
    }

    private static string Origin(RuleCandidate candidate) => candidate.Origin switch
    {
        RuleCandidateOrigin.Learned => "origin:    learned from the corrections below",
        RuleCandidateOrigin.Words => "origin:    from words, not learned from corrections",
        _ => Text($"origin:    imported from pack {candidate.SourcePack}, rule {candidate.SourceRule}"),
    };

    private static string Evidence(CandidateReview review) => review.Evidence is { } evidence
        ? Text($"backtest:  {evidence.PastCatchCount} past catch(es) in the last {evidence.CommitsScanned} commit(s) touching its files; {evidence.CurrentHitCount} current hit(s) (tenet backtest lists them once approved)")
        : "backtest:  the evidence is unreadable; this candidate cannot be approved";

    private static void Corrections(List<string> lines, IReadOnlyList<Correction> corrections)
    {
        foreach (var (correction, index) in corrections.Select((correction, index) => (correction, index + 1)))
        {
            var source = correction.CommitSha is { } sha
                ? $"silent edit in commit {sha[..Math.Min(ShortSha, sha.Length)]}"
                : $"chat correction in session {correction.SessionId}";
            lines.Add(Text($"correction {index} ({source}), {correction.File}:"));
            if (correction.RuleStatement is { } statement)
            {
                Block(lines, "  said:", statement);
            }

            Block(lines, "  before (must be hit):", correction.Before);
            if (correction.After is { } after)
            {
                Block(lines, "  after (must not be hit):", after);
            }
        }
    }

    private static void Examples(List<string> lines, IReadOnlyList<CandidateExample> examples)
    {
        foreach (var (example, index) in examples.Select((example, index) => (example, index + 1)))
        {
            var kind = example.Kind == CandidateExampleKind.Invalid ? "invalid (must be hit)" : "valid (must not be hit)";
            Block(lines, $"example {index.ToString(CultureInfo.InvariantCulture)}, {kind}, written by {Writer(example.Source)}:", example.Code);
        }
    }

    private static string Writer(CandidateExampleSource source) => source switch
    {
        CandidateExampleSource.Developer => "the developer",
        CandidateExampleSource.Llm => "the LLM",
        _ => "the rule pack",
    };

    private static void Conflicts(List<string> lines, IReadOnlyList<RuleConflict> conflicts, string? problem)
    {
        if (problem is not null)
        {
            lines.Add(Text($"conflicts: the conflict check could not run: {problem}"));
            return;
        }

        if (conflicts.Count == 0)
        {
            lines.Add("conflicts: none");
            return;
        }

        lines.AddRange(conflicts.Select(conflict =>
            Text($"conflict:  approved rule {conflict.RuleId} hits valid example {conflict.ExampleIndex + 1} at line {conflict.Line}")));
    }

    // A heading, then the text indented, at most MaxLines lines with the rest counted.
    private static void Block(List<string> lines, string heading, string text)
    {
        lines.Add(Text($"{heading}"));
        var all = text.ReplaceLineEndings("\n").Split('\n');
        lines.AddRange(all.Take(MaxLines).Select(line => "    " + TerminalText.Escape(line)));
        if (all.Length > MaxLines)
        {
            lines.Add(Text($"    ... {all.Length - MaxLines} more line(s)"));
        }
    }

    private static string Text(FormattableString text) => TerminalText.Escape(text.ToString(CultureInfo.InvariantCulture));
}
