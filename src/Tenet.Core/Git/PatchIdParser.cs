using Tenet.Core.Results;

namespace Tenet.Core.Git;

/// <summary>Reads <c>git patch-id</c> output: one "&lt;patch id&gt; &lt;commit sha&gt;" line per commit that has a diff.</summary>
internal static class PatchIdParser
{
    public static Result<IReadOnlyDictionary<string, string>> Parse(string output)
    {
        var patchIds = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = line.Split(' ');
            if (parts.Length != 2 || !GitObjectId.IsValid(parts[0]) || !GitObjectId.IsValid(parts[1]))
            {
                return Result<IReadOnlyDictionary<string, string>>.Failure(
                    new Error(ErrorCode.GitFailed, "git patch-id returned a line that is not '<patch id> <commit>'."));
            }

            patchIds[parts[1]] = parts[0];
        }

        return Result<IReadOnlyDictionary<string, string>>.Success(patchIds);
    }
}
