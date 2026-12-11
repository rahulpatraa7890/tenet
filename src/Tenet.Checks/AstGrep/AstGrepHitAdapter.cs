using System.Text.Json;
using Tenet.Core.Domain;
using Tenet.Core.Results;

namespace Tenet.Checks.AstGrep;

/// <summary>
/// Turns ast-grep's <c>--json=stream</c> output (one hit object per line) into <see cref="Hit"/>s (R-PAT-2; SPEC.md §1):
/// ast-grep's 0-based <c>range.start.line</c> becomes a 1-based line, and its file a path with forward slashes, or
/// empty for a snippet. A line that is not a hit object is <see cref="ErrorCode.CheckEngineFailed"/>.
/// </summary>
internal static class AstGrepHitAdapter
{
    public static Result<IReadOnlyList<Hit>> Read(string output, bool fromSnippet)
    {
        var hits = new List<Hit>();
        foreach (var line in output.Split('\n'))
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            if (ReadHit(line, fromSnippet) is not { } hit)
            {
                return Result<IReadOnlyList<Hit>>.Failure(new Error(
                    ErrorCode.CheckEngineFailed,
                    "ast-grep wrote an output line that is not a hit, so the result cannot be trusted."));
            }

            hits.Add(hit);
        }

        return Result<IReadOnlyList<Hit>>.Success(hits);
    }

    private static Hit? ReadHit(string line, bool fromSnippet)
    {
        try
        {
            using var document = JsonDocument.Parse(line);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("ruleId", out var ruleId) || ruleId.ValueKind != JsonValueKind.String
                || !root.TryGetProperty("file", out var file) || file.ValueKind != JsonValueKind.String
                || !root.TryGetProperty("range", out var range) || range.ValueKind != JsonValueKind.Object
                || !range.TryGetProperty("start", out var start) || start.ValueKind != JsonValueKind.Object
                || !start.TryGetProperty("line", out var startLine) || startLine.ValueKind != JsonValueKind.Number
                || !startLine.TryGetInt32(out var zeroBasedLine) || zeroBasedLine is < 0 or int.MaxValue)
            {
                return null;
            }

            var path = fromSnippet ? string.Empty : file.GetString()!.Replace('\\', '/');
            return new Hit(ruleId.GetString()!, path, zeroBasedLine + 1);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
