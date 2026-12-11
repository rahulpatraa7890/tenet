using Tenet.Core.Checks;
using Tenet.Core.Results;

namespace Tenet.Agent.Generation;

/// <summary>
/// The validation of SPEC.md §7.5 step 2, in order (R-LLM-5; DECISIONS P3-5 h): the rule loads against §5.3
/// (<see cref="ICandidateRuleParser"/>); the check engine accepts it; it hits every invalid example; it hits no valid
/// example. Each example runs on its own, with only the candidate's rule. A refusal by a step is a failed attempt with a
/// reason that names the example, never its text; any other engine failure (RuleInvalid aside) stops generation.
/// </summary>
public sealed class RuleValidationLadder
{
    private readonly ICandidateRuleParser parser;
    private readonly ICheckEngine engine;

    /// <summary>Creates the ladder over the parser and the check engine.</summary>
    public RuleValidationLadder(ICandidateRuleParser parser, ICheckEngine engine)
    {
        ArgumentNullException.ThrowIfNull(parser);
        ArgumentNullException.ThrowIfNull(engine);
        this.parser = parser;
        this.engine = engine;
    }

    internal async Task<Result<LadderOutcome>> RunAsync(
        CandidateRuleText candidate, IReadOnlyList<RuleExample> examples, CancellationToken cancellationToken)
    {
        var parsed = parser.Parse(candidate);
        if (!parsed.IsSuccess)
        {
            return Result<LadderOutcome>.Success(LadderOutcome.Failed("The rule does not load as a rule file: " + parsed.Error.Message));
        }

        var check = parsed.Value;
        var accepted = await engine.ValidateAsync(check, cancellationToken).ConfigureAwait(false);
        if (!accepted.IsSuccess)
        {
            return Rejected(accepted.Error);
        }

        foreach (var example in examples.Where(example => example.MustHit).Concat(examples.Where(example => !example.MustHit)))
        {
            var run = await engine.RunOnSnippetAsync([check], example.Code, cancellationToken).ConfigureAwait(false);
            if (!run.IsSuccess)
            {
                return Rejected(run.Error);
            }

            if (run.Value.Count > 0 != example.MustHit)
            {
                return Result<LadderOutcome>.Success(LadderOutcome.Failed(example.MustHit
                    ? $"The rule does not match {example.Label}, code it must match."
                    : $"The rule matches {example.Label}, code it must not match."));
            }
        }

        return Result<LadderOutcome>.Success(LadderOutcome.Passed(check));
    }

    // RuleInvalid is the rule's fault, so a failed attempt; any other engine failure stops generation (DECISIONS P3-5 g).
    private Result<LadderOutcome> Rejected(Error error) => error.Code == ErrorCode.RuleInvalid
        ? Result<LadderOutcome>.Success(LadderOutcome.Failed($"{engine.Name} rejected the rule: {error.Message}"))
        : Result<LadderOutcome>.Failure(error);
}
