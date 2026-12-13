using System.Text.Json;
using Tenet.Core.Results;

namespace Tenet.Checks.AstGrep;

/// <summary>
/// Turns ast-grep's <c>--json=stream</c> output of a rule with a fix into replacements (R-PAT-2; SPEC.md §7.19): each
/// hit's <c>replacement</c> text and its <c>replacementOffsets</c>, a byte range of the UTF-8 input. A line that is not a
/// hit of the given rule with a replacement, or a range that is outside the input or cuts a character, is
/// <see cref="ErrorCode.CheckEngineFailed"/>, since the result could not be trusted.
/// </summary>
internal static class AstGrepReplacementAdapter
{
    private const string Untrusted = "ast-grep wrote an output line that is not a replacement inside the code, so the fix cannot be trusted.";

    /// <summary>The replacements of <paramref name="ruleId"/> in <paramref name="input"/>, in output order.</summary>
    public static Result<IReadOnlyList<AstGrepReplacement>> Read(string output, string ruleId, ReadOnlySpan<byte> input)
    {
        var replacements = new List<AstGrepReplacement>();
        foreach (var line in output.Split('\n'))
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            if (ReadOne(line, ruleId) is not { } replacement || !Inside(replacement, input))
            {
                return Result<IReadOnlyList<AstGrepReplacement>>.Failure(new Error(ErrorCode.CheckEngineFailed, Untrusted));
            }

            replacements.Add(replacement);
        }

        return Result<IReadOnlyList<AstGrepReplacement>>.Success(replacements);
    }

    private static AstGrepReplacement? ReadOne(string line, string ruleId)
    {
        try
        {
            using var document = JsonDocument.Parse(line);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("ruleId", out var id) || id.ValueKind != JsonValueKind.String || id.GetString() != ruleId
                || !root.TryGetProperty("replacement", out var text) || text.ValueKind != JsonValueKind.String
                || !root.TryGetProperty("replacementOffsets", out var offsets) || offsets.ValueKind != JsonValueKind.Object
                || !offsets.TryGetProperty("start", out var start) || !start.TryGetInt32(out var startByte)
                || !offsets.TryGetProperty("end", out var end) || !end.TryGetInt32(out var endByte))
            {
                return null;
            }

            return new AstGrepReplacement(startByte, endByte, text.GetString()!);
        }
        catch (JsonException)
        {
            return null;
        }
        catch (InvalidOperationException)
        {
            // TryGetInt32 on a value that is not a number.
            return null;
        }
    }

    // The range lies in the input and starts and ends on a character boundary (never on a UTF-8 continuation byte).
    private static bool Inside(AstGrepReplacement replacement, ReadOnlySpan<byte> input) =>
        replacement.Start >= 0 && replacement.Start <= replacement.End && replacement.End <= input.Length
        && IsBoundary(input, replacement.Start) && IsBoundary(input, replacement.End);

    private static bool IsBoundary(ReadOnlySpan<byte> input, int index) => index == input.Length || (input[index] & 0xC0) != 0x80;
}

/// <summary>One concrete replacement: the bytes <c>[Start, End)</c> of the input become <see cref="Text"/>.</summary>
internal sealed record AstGrepReplacement(int Start, int End, string Text);
