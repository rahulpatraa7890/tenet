using Tenet.Core.Redaction;
using Tenet.Core.Results;

namespace Tenet.Core.Generation;

/// <summary>
/// The developer's confirmation of the examples of a rule stated in words (SPEC.md §7.17 step 3; DECISIONS P3-11 a): the
/// examples as proposed, as edited, or none when the developer cancels. Nothing is stored before it answers. The
/// terminal dialogue comes with PLAN T3.11b; tests script it.
/// </summary>
public interface IExampleConfirmation
{
    /// <summary>
    /// The confirmed examples of the rule <paramref name="statement"/>, starting from <paramref name="proposed"/>; null
    /// when the developer cancelled. An example the developer edited has the source Developer (DECISIONS P3-11 i).
    /// </summary>
    Task<Result<WordsExamples?>> ConfirmAsync(Redacted<string> statement, WordsExamples proposed, CancellationToken cancellationToken);
}
