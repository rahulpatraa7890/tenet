using System.Text.Json;
using Tenet.Core.Domain;
using Tenet.Core.Results;

namespace Tenet.Checks.AstGrep;

/// <summary>
/// Turns ast-grep's <c>--json=stream</c> output (one hit object per line) into <see cref="Hit"/>s (R-PAT-2; SPEC.md §1,
/// §7.8): ast-grep's 0-based <c>range.start.line</c> becomes a 1-based line. A file hit must be on one of the requested
/// paths, compared with backslashes read as <c>/</c> on Windows only (elsewhere a backslash is part of a file name), and
/// is reported with that path; a snippet hit has an empty file. Anything else is <see cref="ErrorCode.CheckEngineFailed"/>.
/// </summary>
internal static class AstGrepHitAdapter
{
    /// <summary>Hits of a run on files; <paramref name="requested"/> are the paths ast-grep was given.</summary>
    public static Result<IReadOnlyList<Hit>> ReadFiles(string output, IEnumerable<string> requested, bool windowsPaths)
    {
        var known = requested.Select(path => Normalize(path, windowsPaths)).ToHashSet(StringComparer.Ordinal);
        return Read(output, file =>
        {
            var path = Normalize(file, windowsPaths);
            return known.Contains(path) ? path : null;
        });
    }

    /// <summary>Hits of a run on a snippet; their file is empty.</summary>
    public static Result<IReadOnlyList<Hit>> ReadSnippet(string output) => Read(output, _ => string.Empty);

    private static string Normalize(string path, bool windowsPaths) => windowsPaths ? path.Replace('\\', '/') : path;

    private static Result<IReadOnlyList<Hit>> Read(string output, Func<string, string?> fileOf)
    {
        var hits = new List<Hit>();
        foreach (var line in output.Split('\n'))
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            if (ReadHit(line, fileOf) is not { } hit)
            {
                return Result<IReadOnlyList<Hit>>.Failure(new Error(
                    ErrorCode.CheckEngineFailed,
                    "ast-grep wrote an output line that is not a hit on a requested file, so the result cannot be trusted."));
            }

            hits.Add(hit);
        }

        return Result<IReadOnlyList<Hit>>.Success(hits);
    }

    private static Hit? ReadHit(string line, Func<string, string?> fileOf)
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
                || !startLine.TryGetInt32(out var zeroBasedLine) || zeroBasedLine is < 0 or int.MaxValue
                || fileOf(file.GetString()!) is not { } path)
            {
                return null;
            }

            // A rule run with its fix gives the concrete replacement (SPEC.md §7.8 step 2; DECISIONS W4-f T4.15-1).
            string? replacement = null;
            if (root.TryGetProperty("replacement", out var replaced))
            {
                if (replaced.ValueKind != JsonValueKind.String)
                {
                    return null;
                }

                replacement = replaced.GetString();
            }

            return new Hit(ruleId.GetString()!, path, zeroBasedLine + 1, replacement);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
