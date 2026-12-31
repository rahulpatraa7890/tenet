using Tenet.Agent.Review;
using Tenet.Core.Results;

namespace Tenet.Cli.Review;

/// <summary>
/// The rule-health listing that opens <c>tenet review</c>, before any candidate and also when none is waiting (SPEC.md
/// §7.12 step 2; DECISIONS W4-f T4.10-5): each rule with a local demotion or poor health, then one line per answer,
/// <c>w</c> write the demoted mode into the rule file, <c>c</c> clear the local demotion, <c>s</c> skip, <c>q</c> quit;
/// anything else asks again, and the end of input is quit. Prints nothing when no rule is listed. The result is true when
/// the developer quit; its failure is a failure that stopped the session.
/// </summary>
internal sealed class RuleHealthPrompt
{
    private readonly RuleHealthReview review;
    private readonly TextReader input;
    private readonly TextWriter output;

    public RuleHealthPrompt(RuleHealthReview review, TextReader input, TextWriter output)
    {
        ArgumentNullException.ThrowIfNull(review);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(output);
        this.review = review;
        this.input = input;
        this.output = output;
    }

    /// <summary>Lists the rules and asks about each, in rule id order, until they are done or the developer quits.</summary>
    public async Task<Result<bool>> RunAsync(CancellationToken cancellationToken)
    {
        var listed = await review.ListAsync(cancellationToken).ConfigureAwait(false);
        if (!listed.IsSuccess)
        {
            return Result<bool>.Failure(listed.Error);
        }

        if (listed.Value.Count == 0)
        {
            return Result<bool>.Success(false);
        }

        await output.WriteLineAsync(RuleHealthText.Header(listed.Value.Count)).ConfigureAwait(false);
        foreach (var listing in listed.Value)
        {
            await WriteAsync(RuleHealthText.Rule(listing)).ConfigureAwait(false);
            var answer = await AskAsync(cancellationToken).ConfigureAwait(false);
            if (answer == 'q')
            {
                return Result<bool>.Success(true);
            }

            if (answer == 's')
            {
                continue;
            }

            var outcome = answer == 'w'
                ? await review.WriteAsync(listing.Report.RuleId, cancellationToken).ConfigureAwait(false)
                : await review.ClearAsync(listing.Report.RuleId, cancellationToken).ConfigureAwait(false);
            if (!outcome.IsSuccess)
            {
                return Result<bool>.Failure(outcome.Error);
            }

            await WriteAsync(RuleHealthText.Outcome(outcome.Value)).ConfigureAwait(false);
        }

        return Result<bool>.Success(false);
    }

    // One of w, c, s, q; the end of input is q.
    private async Task<char> AskAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            await output.WriteAsync(RuleHealthText.Prompt).ConfigureAwait(false);
            await output.FlushAsync(cancellationToken).ConfigureAwait(false);
            var line = await input.ReadLineAsync(cancellationToken).ConfigureAwait(false);
            if (line is null)
            {
                await output.WriteLineAsync().ConfigureAwait(false);
                return 'q';
            }

            if (line.Trim() is { Length: 1 } key && "wcsq".Contains(key[0], StringComparison.Ordinal))
            {
                return key[0];
            }
        }
    }

    private async Task WriteAsync(IReadOnlyList<string> lines)
    {
        foreach (var line in lines)
        {
            await output.WriteLineAsync(line).ConfigureAwait(false);
        }
    }
}
