using System.Text;
using Tenet.Core.Checks;
using Tenet.Core.Repository;
using Tenet.Core.Results;

namespace Tenet.Checks.Fixes;

/// <summary>
/// The <c>tenet fix</c> file writer (SPEC.md §7.19 step 5 and its details; DECISIONS W4-f T4.15-4; FR-24; R-REV-4). Per
/// file: one read through <see cref="IGuardedFiles"/> (1 MiB, UTF-8, no link, inside the repository root); each rule's
/// replacements from the fix applier on that text, in rule-id order, keeping only those that start on a selected hit's
/// line, change the code, and do not overlap a replacement already kept (an earlier rule's wins; the rule of one left out
/// is named in <see cref="FixedFile.LeftOutRuleIds"/>, DECISIONS T4.15-a2); the new text computed by
/// Tenet from the byte ranges; the file read again and compared with the first read just before writing (a file that
/// changed is left alone: <c>changed while fixing</c>); then one whole-file write (SPEC.md §5.7). One pass, no loop to a
/// fixed point. A leading byte order mark is kept and is not part of the code the engine sees; in a file whose line ends
/// are CRLF, each line feed a replacement adds is written as CRLF. Nothing is written under <c>--dry-run</c>.
/// </summary>
public sealed class FileFixer
{
    /// <summary>The largest file <c>tenet fix</c> reads, in bytes (DECISIONS W4-f T4.15-4).</summary>
    public const int MaxFileBytes = 1024 * 1024;

    /// <summary>Why a file was not written: it changed between the first read and the write.</summary>
    public const string ChangedWhileFixing = "changed while fixing";

    private const char ByteOrderMark = '\uFEFF';

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private readonly IGuardedFiles files;
    private readonly IFixApplier applier;
    private readonly string repositoryRoot;

    /// <summary>A writer for files of the repository at <paramref name="repositoryRoot"/>.</summary>
    public FileFixer(IGuardedFiles files, IFixApplier applier, string repositoryRoot)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(applier);
        ArgumentException.ThrowIfNullOrWhiteSpace(repositoryRoot);
        this.files = files;
        this.applier = applier;
        this.repositoryRoot = repositoryRoot;
    }

    /// <summary>
    /// Makes the <paramref name="targets"/>' fixes in the repo-relative, forward-slash <paramref name="file"/>. The file
    /// fixed, or null when nothing in it needed a change; a failure (the reason, for the developer) when it could not be
    /// fixed, and then nothing was written to it.
    /// </summary>
    public async Task<Result<FixedFile?>> FixAsync(string file, IReadOnlyList<FixTarget> targets, bool dryRun, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(file);
        ArgumentNullException.ThrowIfNull(targets);
        var path = Path.Combine(repositoryRoot, file.Replace('/', Path.DirectorySeparatorChar));
        var read = Read(path);
        if (!read.IsSuccess)
        {
            return Result<FixedFile?>.Failure(read.Error);
        }

        var original = read.Value;
        var hasMark = original.Length > 0 && original[0] == ByteOrderMark;
        var code = hasMark ? original[1..] : original;
        var input = Utf8.GetBytes(code);
        var lineStarts = LineStarts(input);
        var crlf = UsesCrlf(code);

        var kept = new List<(FixReplacement Replacement, string RuleId)>();
        var leftOut = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var target in targets.OrderBy(target => target.Check.RuleId, StringComparer.Ordinal))
        {
            var found = await applier.FindReplacementsAsync(target.Check, target.Fix, code, cancellationToken).ConfigureAwait(false);
            if (!found.IsSuccess)
            {
                return Result<FixedFile?>.Failure(new Error(found.Error.Code, found.Error.Code == ErrorCode.RuleInvalid
                    ? $"the check engine does not accept the fix of rule {target.Check.RuleId}"
                    : $"the fix of rule {target.Check.RuleId} could not be applied: {found.Error.Message}"));
            }

            foreach (var replacement in found.Value.OrderBy(item => item.Start).ThenByDescending(item => item.End))
            {
                var text = crlf ? WithCrlf(replacement.Text) : replacement.Text;
                if (!target.Lines.Contains(LineIndex(lineStarts, replacement.Start) + 1)
                    || Utf8.GetString(input, replacement.Start, replacement.End - replacement.Start) == text)
                {
                    continue;
                }

                if (kept.Any(entry => Overlaps(entry.Replacement, replacement)))
                {
                    leftOut.Add(target.Check.RuleId);
                }
                else
                {
                    kept.Add((replacement with { Text = text }, target.Check.RuleId));
                }
            }
        }

        if (kept.Count == 0)
        {
            return Result<FixedFile?>.Success(null);
        }

        var ordered = kept.Select(entry => entry.Replacement).OrderBy(replacement => replacement.Start).ToList();
        var fixedFile = new FixedFile(
            file,
            ordered.Count,
            [.. kept.Select(entry => entry.RuleId).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)],
            Hunks(input, lineStarts, ordered))
        {
            LeftOutRuleIds = [.. leftOut],
        };
        if (dryRun)
        {
            return Result<FixedFile?>.Success(fixedFile);
        }

        // Read again just before the write: an editor or tool that changed the file meanwhile keeps its change.
        var again = Read(path);
        if (!again.IsSuccess || again.Value != original)
        {
            return Result<FixedFile?>.Failure(new Error(ErrorCode.FileNotEditable, ChangedWhileFixing));
        }

        var written = files.WriteText(repositoryRoot, path, (hasMark ? ByteOrderMark.ToString() : string.Empty) + Splice(input, 0, input.Length, ordered), executable: false);
        return written.IsSuccess ? Result<FixedFile?>.Success(fixedFile) : Result<FixedFile?>.Failure(written.Error);
    }

    private Result<string> Read(string path)
    {
        var read = files.ReadText(repositoryRoot, path, MaxFileBytes);
        if (!read.IsSuccess)
        {
            return Result<string>.Failure(read.Error);
        }

        return read.Value is { } text
            ? Result<string>.Success(text)
            : Result<string>.Failure(new Error(ErrorCode.FileNotFound, "it no longer exists"));
    }

    // Two replacements overlap when their byte ranges share a byte, or both insert at the same place.
    private static bool Overlaps(FixReplacement kept, FixReplacement other) =>
        (kept.Start < other.End && other.Start < kept.End) || (kept.Start == other.Start && (kept.Start == kept.End || other.Start == other.End));

    // The file's line ends are CRLF when its first line feed follows a carriage return.
    private static bool UsesCrlf(string code)
    {
        var lineFeed = code.IndexOf('\n', StringComparison.Ordinal);
        return lineFeed > 0 && code[lineFeed - 1] == '\r';
    }

    private static string WithCrlf(string text)
    {
        var result = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\n' && (i == 0 || text[i - 1] != '\r'))
            {
                result.Append('\r');
            }

            result.Append(text[i]);
        }

        return result.ToString();
    }

    // The byte offset where each line starts; after a final line feed an empty last line starts at the end.
    private static int[] LineStarts(byte[] input)
    {
        var starts = new List<int> { 0 };
        for (var i = 0; i < input.Length; i++)
        {
            if (input[i] == (byte)'\n')
            {
                starts.Add(i + 1);
            }
        }

        return [.. starts];
    }

    // The 0-based line that holds the byte offset.
    private static int LineIndex(int[] lineStarts, int offset)
    {
        var index = Array.BinarySearch(lineStarts, offset);
        return index >= 0 ? index : ~index - 1;
    }

    // The bytes [from, to) of the input with the replacements inside that range made (the replacements are in start order
    // and do not overlap).
    private static string Splice(byte[] input, int from, int to, IEnumerable<FixReplacement> ordered)
    {
        var result = new StringBuilder();
        var copied = from;
        foreach (var replacement in ordered.Where(item => item.Start >= from && item.End <= to))
        {
            result.Append(Utf8.GetString(input, copied, replacement.Start - copied)).Append(replacement.Text);
            copied = replacement.End;
        }

        return result.Append(Utf8.GetString(input, copied, to - copied)).ToString();
    }

    // The changed runs of lines: each replacement covers the whole lines it touches, runs that share a line are merged,
    // and the lines a run leaves as they were are trimmed from both ends, so only changed lines are shown (-U0).
    private static List<FixHunk> Hunks(byte[] input, int[] lineStarts, IReadOnlyList<FixReplacement> ordered)
    {
        var runs = new List<(int First, int Last, List<FixReplacement> Replacements)>();
        foreach (var replacement in ordered)
        {
            var first = LineIndex(lineStarts, replacement.Start);
            var last = LineIndex(lineStarts, replacement.End);
            if (runs.Count > 0 && first <= runs[^1].Last)
            {
                runs[^1].Replacements.Add(replacement);
                runs[^1] = (runs[^1].First, Math.Max(runs[^1].Last, last), runs[^1].Replacements);
            }
            else
            {
                runs.Add((first, last, [replacement]));
            }
        }

        var hunks = new List<FixHunk>();
        var shift = 0;
        foreach (var (first, last, replacements) in runs)
        {
            var from = lineStarts[first];
            var to = last + 1 < lineStarts.Length ? lineStarts[last + 1] - 1 : input.Length;
            var oldLines = Lines(Utf8.GetString(input, from, to - from));
            var newLines = Lines(Splice(input, from, to, replacements));
            var same = 0;
            while (same < oldLines.Count && same < newLines.Count && oldLines[same] == newLines[same])
            {
                same++;
            }

            var sameAtEnd = 0;
            while (sameAtEnd < oldLines.Count - same && sameAtEnd < newLines.Count - same && oldLines[^(sameAtEnd + 1)] == newLines[^(sameAtEnd + 1)])
            {
                sameAtEnd++;
            }

            var removed = oldLines.Skip(same).Take(oldLines.Count - same - sameAtEnd).ToList();
            var added = newLines.Skip(same).Take(newLines.Count - same - sameAtEnd).ToList();
            if (removed.Count + added.Count == 0)
            {
                continue;
            }

            var oldStart = first + 1 + same;
            hunks.Add(new FixHunk(oldStart, removed, oldStart + shift, added));
            shift += added.Count - removed.Count;
        }

        return hunks;
    }

    // Lines without their line ends (a line feed, and a carriage return before it).
    private static List<string> Lines(string text) => [.. text.Split('\n').Select(line => line.EndsWith('\r') ? line[..^1] : line)];
}
