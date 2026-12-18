using System.Globalization;
using Tenet.Agent.Review;
using Tenet.Core.Results;

namespace Tenet.Cli.Review;

/// <summary>
/// The interactive loop of <c>tenet review</c> (SPEC.md §7.7; DECISIONS P3-9 (h), (m)): shows each proposed candidate and
/// reads one line per answer, <c>a</c> approve, <c>e</c> edit, <c>r</c> reject, <c>s</c> skip, <c>q</c> quit; anything
/// else asks again, and the end of input is quit. A rule is approved only on the developer's <c>a</c> (hard rule 12). A
/// refused choice is printed and asked again; an edit that was saved shows the candidate again. The result's failure is
/// a failure that stopped the session.
/// </summary>
internal sealed class ReviewPrompt
{
    private readonly ReviewService service;
    private readonly TextReader input;
    private readonly TextWriter output;

    public ReviewPrompt(ReviewService service, TextReader input, TextWriter output)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(output);
        this.service = service;
        this.input = input;
        this.output = output;
    }

    /// <summary>Reviews every proposed candidate, in id order, until they are done or the developer quits.</summary>
    public async Task<Result> RunAsync(CancellationToken cancellationToken)
    {
        var listed = await service.ListAsync(cancellationToken).ConfigureAwait(false);
        if (!listed.IsSuccess)
        {
            return Result.Failure(listed.Error);
        }

        if (listed.Value.Count == 0)
        {
            await output.WriteLineAsync("tenet review: no rule candidate is waiting for review.").ConfigureAwait(false);
            return Result.Success();
        }

        foreach (var candidate in listed.Value)
        {
            var reviewed = await ReviewAsync(candidate.Id, cancellationToken).ConfigureAwait(false);
            if (!reviewed.IsSuccess || reviewed.Value)
            {
                return reviewed.IsSuccess ? Result.Success() : Result.Failure(reviewed.Error);
            }
        }

        await output.WriteLineAsync("tenet review: done.").ConfigureAwait(false);
        return Result.Success();
    }

    // One candidate until it is decided or skipped; true when the developer quit.
    private async Task<Result<bool>> ReviewAsync(long candidateId, CancellationToken cancellationToken)
    {
        var show = true;
        while (true)
        {
            if (show)
            {
                var shown = await service.ShowAsync(candidateId, cancellationToken).ConfigureAwait(false);
                if (!shown.IsSuccess)
                {
                    return Result<bool>.Failure(shown.Error);
                }

                if (shown.Value is not { } review)
                {
                    await output.WriteLineAsync(string.Create(CultureInfo.InvariantCulture, $"tenet review: candidate {candidateId} is no longer waiting; skipped.")).ConfigureAwait(false);
                    return Result<bool>.Success(false);
                }

                await WriteAsync(ReviewText.Candidate(review)).ConfigureAwait(false);
            }

            var answer = await AskAsync(cancellationToken).ConfigureAwait(false);
            if (answer is 'q' or 's')
            {
                return Result<bool>.Success(answer == 'q');
            }

            var outcome = await ChooseAsync(answer, candidateId, cancellationToken).ConfigureAwait(false);
            if (!outcome.IsSuccess)
            {
                return Result<bool>.Failure(outcome.Error);
            }

            await WriteAsync(ReviewText.Outcome(outcome.Value)).ConfigureAwait(false);
            if (outcome.Value.Kind is ReviewOutcomeKind.Approved or ReviewOutcomeKind.Rejected)
            {
                return Result<bool>.Success(false);
            }

            show = outcome.Value.Kind == ReviewOutcomeKind.Edited;
        }
    }

    private Task<Result<ReviewOutcome>> ChooseAsync(char answer, long candidateId, CancellationToken cancellationToken) => answer switch
    {
        'a' => service.ApproveAsync(candidateId, cancellationToken),
        'e' => service.EditAsync(candidateId, cancellationToken),
        _ => service.RejectAsync(candidateId, cancellationToken),
    };

    // One of a, e, r, s, q; the end of input is q.
    private async Task<char> AskAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            await output.WriteAsync(ReviewText.Prompt).ConfigureAwait(false);
            await output.FlushAsync(cancellationToken).ConfigureAwait(false);
            var line = await input.ReadLineAsync(cancellationToken).ConfigureAwait(false);
            if (line is null)
            {
                await output.WriteLineAsync().ConfigureAwait(false);
                return 'q';
            }

            if (line.Trim() is { Length: 1 } key && "aersq".Contains(key[0], StringComparison.Ordinal))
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
