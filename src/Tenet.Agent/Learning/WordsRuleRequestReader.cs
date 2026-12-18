using Tenet.Agent.Generation;
using Tenet.Core.Generation;
using Tenet.Core.Redaction;
using Tenet.Core.Repository;
using Tenet.Core.Results;

namespace Tenet.Agent.Learning;

/// <summary>
/// Reads what <c>tenet learn --rule</c> was given (SPEC.md §7.17 step 1; DECISIONS P3-11 j, n): the statement, not
/// blank and at most <see cref="MaxStatementLength"/> characters, and each example file, read through the guarded reader
/// (links refused) with a <see cref="MaxExampleFileBytes"/> cap and within the example limits. Every text is redacted
/// first and checked on its redacted form (R-SEC-1). A refusal never echoes the text.
/// </summary>
public sealed class WordsRuleRequestReader
{
    /// <summary>The longest statement, in characters.</summary>
    public const int MaxStatementLength = 500;

    /// <summary>The most bytes read from an example file.</summary>
    public const int MaxExampleFileBytes = 64 * 1024;

    private readonly IGuardedFiles files;
    private readonly IRedactor redactor;
    private readonly int maxCorrectionLines;

    /// <summary>Creates the reader; <paramref name="maxCorrectionLines"/> is the repo config's <c>learning.max_correction_lines</c>.</summary>
    public WordsRuleRequestReader(IGuardedFiles files, IRedactor redactor, int maxCorrectionLines)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(redactor);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxCorrectionLines, 1);
        this.files = files;
        this.redactor = redactor;
        this.maxCorrectionLines = maxCorrectionLines;
    }

    /// <summary>The request, or ExampleInvalid, FileNotFound or the guarded reader's error.</summary>
    public Result<WordsRuleRequest> Read(string statement, string? badPath, string? goodPath)
    {
        ArgumentNullException.ThrowIfNull(statement);
        var redacted = redactor.Redact(statement);
        if (string.IsNullOrWhiteSpace(redacted.Value) || redacted.Value.Length > MaxStatementLength)
        {
            return Result<WordsRuleRequest>.Failure(new Error(
                ErrorCode.ExampleInvalid, $"the rule statement must not be blank and must be at most {MaxStatementLength} characters."));
        }

        var bad = Example(badPath, "--bad");
        if (!bad.IsSuccess)
        {
            return Result<WordsRuleRequest>.Failure(bad.Error);
        }

        var good = Example(goodPath, "--good");
        return good.IsSuccess
            ? Result<WordsRuleRequest>.Success(new WordsRuleRequest(redacted, bad.Value, good.Value))
            : Result<WordsRuleRequest>.Failure(good.Error);
    }

    private Result<Redacted<string>?> Example(string? path, string option)
    {
        if (path is null)
        {
            return Result<Redacted<string>?>.Success(null);
        }

        var full = Path.GetFullPath(path);
        var read = files.ReadText(Path.GetDirectoryName(full) ?? full, full, MaxExampleFileBytes);
        if (!read.IsSuccess)
        {
            return Result<Redacted<string>?>.Failure(read.Error);
        }

        if (read.Value is not { } text)
        {
            return Result<Redacted<string>?>.Failure(new Error(ErrorCode.FileNotFound, $"the {option} file does not exist."));
        }

        var redacted = redactor.Redact(text);
        return WordsExampleLimits.Fits(redacted.Value, maxCorrectionLines)
            ? Result<Redacted<string>?>.Success(redacted)
            : Result<Redacted<string>?>.Failure(new Error(
                ErrorCode.ExampleInvalid,
                $"the {option} file must be a snippet that is not blank, of at most {maxCorrectionLines} lines (learning.max_correction_lines) and 4,000 characters, never a whole source file."));
    }
}
