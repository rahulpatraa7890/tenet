using Tenet.Core.Results;

namespace Tenet.Core.Git;

/// <summary>
/// Reads <c>git log -z --name-only</c> output in the backtest's format (R-PAT-2): each commit is an empty field, then its
/// sha and its parents (space-separated), then its file names, the first one after a newline.
/// </summary>
internal static class GitHistoryParser
{
    private const int FieldsPerCommit = 3;

    public static Result<IReadOnlyList<HistoryCommit>> Parse(string output)
    {
        var fields = output.Split('\0');
        var commits = new List<HistoryCommit>();
        var index = 0;
        while (index < fields.Length - 1)
        {
            if (fields[index].Length != 0 || index + FieldsPerCommit > fields.Length)
            {
                return Unreadable();
            }

            var sha = fields[index + 1];
            var parents = fields[index + 2].TrimEnd('\n').Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (!GitObjectId.IsValid(sha) || !parents.All(GitObjectId.IsValid))
            {
                return Unreadable();
            }

            index += FieldsPerCommit;
            var files = new List<string>();
            for (; index < fields.Length && fields[index].Length != 0; index++)
            {
                var file = files.Count == 0 ? fields[index].TrimStart('\n') : fields[index];
                if (file.Length != 0)
                {
                    files.Add(file);
                }
            }

            commits.Add(new HistoryCommit(sha, parents.Length > 0 ? parents[0] : null, files));
        }

        return Result<IReadOnlyList<HistoryCommit>>.Success(commits);
    }

    private static Result<IReadOnlyList<HistoryCommit>> Unreadable() =>
        Result<IReadOnlyList<HistoryCommit>>.Failure(new Error(ErrorCode.GitFailed, "git log returned output Tenet cannot read."));
}
