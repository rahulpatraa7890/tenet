using System.Globalization;
using Tenet.Core.Domain;
using Tenet.Core.Results;

namespace Tenet.Core.Git;

/// <summary>
/// Reads <c>git log -z --name-only</c> output in GitClient's format (R-PAT-2): each commit is an empty field, then
/// sha, committer date, author name and message, then its file names, the first one after a newline.
/// </summary>
internal static class GitLogParser
{
    private const int FieldsPerCommit = 5;

    public static Result<IReadOnlyList<Commit>> Parse(string output, IReadOnlyDictionary<string, string> patchIds)
    {
        var fields = output.Split('\0');
        var commits = new List<Commit>();
        var index = 0;
        while (index < fields.Length - 1)
        {
            if (fields[index].Length != 0 || index + FieldsPerCommit > fields.Length)
            {
                return Unreadable();
            }

            var sha = fields[index + 1];
            if (!GitObjectId.IsValid(sha) || !DateTimeOffset.TryParse(
                    fields[index + 2], CultureInfo.InvariantCulture, DateTimeStyles.None, out var timestamp))
            {
                return Unreadable();
            }

            var author = fields[index + 3];
            var message = fields[index + 4].TrimEnd('\n');
            index += FieldsPerCommit;
            var files = new List<string>();
            for (; index < fields.Length && fields[index].Length != 0; index++)
            {
                files.Add(files.Count == 0 ? fields[index].TrimStart('\n') : fields[index]);
            }

            commits.Add(new Commit(
                sha, patchIds.GetValueOrDefault(sha, string.Empty), timestamp.ToUniversalTime(), author, message, files));
        }

        return Result<IReadOnlyList<Commit>>.Success(commits);
    }

    private static Result<IReadOnlyList<Commit>> Unreadable() =>
        Result<IReadOnlyList<Commit>>.Failure(new Error(ErrorCode.GitFailed, "git log returned output Tenet cannot read."));
}
