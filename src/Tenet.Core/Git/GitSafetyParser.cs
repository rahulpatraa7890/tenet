using Tenet.Core.Results;

namespace Tenet.Core.Git;

/// <summary>
/// Reads the output of <see cref="GitCommandLine.SafetyQuery"/> (<c>&lt;key&gt;\n&lt;value&gt;\0</c> per entry) into
/// the filter drivers to blank and the empty tree of the repository's object format.
/// </summary>
internal static class GitSafetyParser
{
    private const string Sha1EmptyTree = "4b825dc642cb6eb9a060e54bf8d69288fbee4904";
    private const string Sha256EmptyTree = "6ef19b41225c5369f1c104d45d8d85efa9b057b53b14b4b9b939dd74decc5321";
    private const string ObjectFormatKey = "extensions.objectformat";
    private const string FilterPrefix = "filter.";

    public static Result<GitSafety> Parse(string output, string repositoryRoot, string emptyAttributesFile)
    {
        var drivers = new SortedSet<string>(StringComparer.Ordinal);
        var emptyTree = Sha1EmptyTree;
        foreach (var entry in output.Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            var newline = entry.IndexOf('\n', StringComparison.Ordinal);
            var key = newline < 0 ? entry : entry[..newline];
            var value = newline < 0 ? string.Empty : entry[(newline + 1)..];
            if (key == ObjectFormatKey)
            {
                emptyTree = value == "sha256" ? Sha256EmptyTree : Sha1EmptyTree;
                continue;
            }

            var lastDot = key.LastIndexOf('.');
            if (!key.StartsWith(FilterPrefix, StringComparison.Ordinal) || lastDot <= FilterPrefix.Length)
            {
                return Unreadable();
            }

            // "-c filter.<driver>.clean=" splits at the first '=', so a driver name with '=' cannot be blanked: refuse
            // to run git at all rather than risk running its filter.
            var driver = key[FilterPrefix.Length..lastDot];
            if (driver.Contains('=', StringComparison.Ordinal))
            {
                return Result<GitSafety>.Failure(new Error(
                    ErrorCode.GitFailed, "The repository names a git filter driver that Tenet cannot turn off safely."));
            }

            drivers.Add(driver);
        }

        return Result<GitSafety>.Success(new GitSafety(repositoryRoot, emptyAttributesFile, [.. drivers], emptyTree));
    }

    private static Result<GitSafety> Unreadable() =>
        Result<GitSafety>.Failure(new Error(ErrorCode.GitFailed, "git config returned output Tenet cannot read."));
}
