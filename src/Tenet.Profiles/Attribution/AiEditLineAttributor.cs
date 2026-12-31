using Tenet.Core.Domain;
using Tenet.Core.Profiles;
using Tenet.Core.Results;
using Tenet.Core.Storage;
using Tenet.Profiles.Models;

namespace Tenet.Profiles.Attribution;

/// <summary>
/// Pre-commit and <c>tenet check</c>: the model of the recorded AI edit whose lines contain the hit, else
/// <c>unknown</c> (SPEC.md §7.9 Details; DECISIONS W4-f T5.1-1). The candidates are the AI edits of the same file,
/// newest first, at most 200; the first whose LF-normalised written text holds the hit's line, trimmed, as a whole
/// (trimmed) line wins. A blank line, or one with no letter or digit, never matches. Both sides are redacted text:
/// the hit's line as its content hash reads it (SPEC.md §7.8 Details, T4.3-2) and <c>ai_edits.after_text</c>.
/// </summary>
public sealed class AiEditLineAttributor : IModelAttributor
{
    private const int MaxCandidates = 200;

    private static readonly Result<string> Unknown = Result<string>.Success(ModelName.Unknown);

    private readonly IAiEditAttributionStore aiEdits;

    /// <summary>Reads the candidate AI edits from <paramref name="aiEdits"/>.</summary>
    public AiEditLineAttributor(IAiEditAttributionStore aiEdits)
    {
        ArgumentNullException.ThrowIfNull(aiEdits);
        this.aiEdits = aiEdits;
    }

    /// <inheritdoc />
    public async Task<Result<string>> AttributeAsync(ModelAttributionInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        var line = input.Line.Value.Trim();
        if (!line.Any(char.IsLetterOrDigit))
        {
            return Unknown;
        }

        var candidates = await aiEdits.ListNewestByFileAsync(input.File.Value, MaxCandidates, cancellationToken).ConfigureAwait(false);
        if (!candidates.IsSuccess)
        {
            return Result<string>.Failure(candidates.Error);
        }

        foreach (var edit in candidates.Value)
        {
            if (HoldsWholeLine(edit.AfterText, line))
            {
                return Result<string>.Success(NamedModel.Of(edit.Model) ?? ModelName.Unknown);
            }
        }

        return Unknown;
    }

    private static bool HoldsWholeLine(string written, string line)
    {
        var normalised = written.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        foreach (var writtenLine in normalised.Split('\n'))
        {
            if (writtenLine.AsSpan().Trim().SequenceEqual(line))
            {
                return true;
            }
        }

        return false;
    }
}
