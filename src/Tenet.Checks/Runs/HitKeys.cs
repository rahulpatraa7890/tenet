using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using Tenet.Core.Domain;
using Tenet.Core.Redaction;
using Tenet.Core.Repository;

namespace Tenet.Checks.Runs;

/// <summary>
/// Gives each engine hit its content hash and occurrence (SPEC.md §7.8 step 6; DECISIONS T4.3-1, W4-f T4.3-2) and the
/// redacted line they are taken from. The hash is the SHA-256 of the hit's line, redacted, trailing whitespace trimmed,
/// with an LF, as 64 lowercase hex digits. A file that cannot be read gives every hit in it the hash of the empty string,
/// with one logged warning; a hit is never dropped. A file checked from the index is read from its staged content
/// (DECISIONS W4-d T4.5 (8)). The occurrence is counted over all the engine's hits, before any hit filter, so it is the
/// same from run to run.
/// </summary>
internal sealed partial class HitKeys(IGuardedFiles files, IRedactor redactor, ILogger logger)
{
    private static readonly string EmptyHash = Sha256(string.Empty);

    /// <summary>The key of every hit of <paramref name="hits"/>, in their given order.</summary>
    public IReadOnlyList<KeyedHit> Key(string repositoryRoot, IReadOnlyList<Hit> hits, IReadOnlyDictionary<string, string> staged)
    {
        var linesByFile = new Dictionary<string, string[]?>(StringComparer.Ordinal);
        var texts = new List<Redacted<string>>(hits.Count);
        var hashes = new List<string>(hits.Count);
        foreach (var hit in hits)
        {
            if (!linesByFile.TryGetValue(hit.File, out var lines))
            {
                lines = CheckedFileLines.Read(files, repositoryRoot, hit.File, staged);
                linesByFile.Add(hit.File, lines);
                if (lines is null)
                {
                    FileUnreadable(logger, hit.File);
                }
            }

            var text = lines is not null && hit.Line <= lines.Length ? redactor.Redact(lines[hit.Line - 1].TrimEnd()) : null;
            texts.Add(text ?? redactor.Redact(string.Empty));
            hashes.Add(text is { } line ? Sha256(line.Value + "\n") : EmptyHash);
        }

        var occurrences = new int[hits.Count];
        foreach (var group in Enumerable.Range(0, hits.Count).GroupBy(i => (hits[i].RuleId, hits[i].File, hashes[i])))
        {
            var occurrence = 0;
            foreach (var i in group.OrderBy(i => hits[i].Line))
            {
                occurrences[i] = occurrence++;
            }
        }

        return [.. hits.Select((hit, i) => new KeyedHit(hit, hashes[i], occurrences[i], texts[i]))];
    }

    private static string Sha256(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    [LoggerMessage(EventId = 130, Level = LogLevel.Warning,
        Message = "check: could not read {File} to hash its violating lines; its hits are recorded with the hash of the empty string")]
    private static partial void FileUnreadable(ILogger logger, string file);
}
