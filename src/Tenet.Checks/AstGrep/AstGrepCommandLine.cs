using Tenet.Core.Results;

namespace Tenet.Checks.AstGrep;

/// <summary>
/// Plans ast-grep runs within the command-line limit (DECISIONS P3-2 h; SPEC.md §7.8). Windows allows 32,767
/// characters; every OS keeps each command line within 24,000, counted as Windows quotes it. Rules are packed into
/// groups of at most 12,000 characters and, for each group, files into batches that keep the line within the budget.
/// </summary>
internal static class AstGrepCommandLine
{
    /// <summary>The most characters one command line may take.</summary>
    public const int Budget = 24_000;

    /// <summary>The most characters the rules of one run take when the rules must be split.</summary>
    public const int RuleGroupBudget = 12_000;

    /// <summary>One argument's length once Windows quotes it: a space, two quotes, an escape before each quote or backslash.</summary>
    public static int Length(string argument) =>
        argument.Length + 3 + argument.Count(character => character is '"' or '\\');

    /// <summary>The whole command line's length.</summary>
    public static int Length(string fileName, IEnumerable<string> arguments) => Length(fileName) + arguments.Sum(Length);

    /// <summary>The first rule line too large to pass even on its own, if any.</summary>
    public static int? TooLargeRule(IReadOnlyList<string> ruleLines)
    {
        for (var index = 0; index < ruleLines.Count; index++)
        {
            if (Length(ruleLines[index]) > RuleGroupBudget)
            {
                return index;
            }
        }

        return null;
    }

    /// <summary>Packs rule lines, in order, into <c>--inline-rules</c> texts of at most <see cref="RuleGroupBudget"/> each.</summary>
    public static IReadOnlyList<string> RuleGroups(IReadOnlyList<string> ruleLines)
    {
        var groups = new List<string>();
        var current = new List<string>();
        var length = 0;
        foreach (var line in ruleLines)
        {
            // Joined, the group is one argument: its quotes and space once, each line's text, a separator between lines.
            var added = Length(line) - 3 + (current.Count > 0 ? AstGrepInlineRules.Separator.Length : 3);
            if (current.Count > 0 && length + added > RuleGroupBudget)
            {
                groups.Add(AstGrepInlineRules.Join(current));
                current.Clear();
                added = Length(line);
                length = 0;
            }

            current.Add(line);
            length += added;
        }

        if (current.Count > 0)
        {
            groups.Add(AstGrepInlineRules.Join(current));
        }

        return groups;
    }

    /// <summary>Packs files, in order, into batches that keep <paramref name="fixedLength"/> plus the batch within the budget.</summary>
    public static Result<IReadOnlyList<IReadOnlyList<string>>> FileBatches(int fixedLength, IReadOnlyList<string> files)
    {
        var batches = new List<IReadOnlyList<string>>();
        var current = new List<string>();
        var length = fixedLength;
        foreach (var file in files)
        {
            var fileLength = Length(file);
            if (fixedLength + fileLength > Budget)
            {
                return Result<IReadOnlyList<IReadOnlyList<string>>>.Failure(new Error(
                    ErrorCode.CheckEngineFailed,
                    FormattableString.Invariant($"A file path of {file.Length} characters is too long to pass to ast-grep.")));
            }

            if (length + fileLength > Budget)
            {
                batches.Add(current);
                current = [];
                length = fixedLength;
            }

            current.Add(file);
            length += fileLength;
        }

        if (current.Count > 0)
        {
            batches.Add(current);
        }

        return Result<IReadOnlyList<IReadOnlyList<string>>>.Success(batches);
    }
}
