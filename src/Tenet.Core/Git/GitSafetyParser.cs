using System.Text;
using Tenet.Core.Results;

namespace Tenet.Core.Git;

/// <summary>
/// Reads the raw bytes of <see cref="GitCommandLine.SafetyQuery"/> (<c>&lt;key&gt;\n&lt;value&gt;\0</c> per entry, or
/// <c>&lt;key&gt;\0</c> for a key with no value; the whole config) into
/// the filter drivers to blank and the empty tree of the repository's object format (SPEC.md §7.13). A driver can be
/// blanked only if its name goes back to git in argv unchanged, so a name outside <c>[A-Za-z0-9._-]</c>, longer than
/// 128 characters, or more than 64 drivers in all, refuses the call (fail closed), as does a listing whose last entry
/// does not end in <c>\0</c>.
/// </summary>
internal static class GitSafetyParser
{
    private const int MaxDriverNameLength = 128;
    private const int MaxDrivers = 64;
    private const string Sha1EmptyTree = "4b825dc642cb6eb9a060e54bf8d69288fbee4904";
    private const string Sha256EmptyTree = "6ef19b41225c5369f1c104d45d8d85efa9b057b53b14b4b9b939dd74decc5321";

    private static ReadOnlySpan<byte> ObjectFormatKey => "extensions.objectformat"u8;

    private static ReadOnlySpan<byte> FilterPrefix => "filter."u8;

    private static ReadOnlySpan<byte> Sha256 => "sha256"u8;

    public static Result<GitSafety> Parse(ReadOnlySpan<byte> output, string repositoryRoot)
    {
        // Every entry git lists ends in \0: a listing that does not was cut off, and a driver could be missing from it.
        if (!output.IsEmpty && output[^1] != 0)
        {
            return Failure("git's config listing was cut off, so Tenet cannot tell which git filter drivers to turn off.");
        }

        var drivers = new SortedSet<string>(StringComparer.Ordinal);
        var emptyTree = Sha1EmptyTree;
        foreach (var range in output.Split((byte)0))
        {
            var entry = output[range];
            if (entry.IsEmpty)
            {
                continue;
            }

            var newline = entry.IndexOf((byte)'\n');
            var key = newline < 0 ? entry : entry[..newline];
            if (key.SequenceEqual(ObjectFormatKey))
            {
                emptyTree = entry[(newline + 1)..].SequenceEqual(Sha256) ? Sha256EmptyTree : Sha1EmptyTree;
                continue;
            }

            // The whole config is listed; only "filter.<name>.clean|process|smudge" names a program to blank. Every other
            // key is skipped unread, whatever bytes it or its value holds.
            var lastDot = key.LastIndexOf((byte)'.');
            if (!key.StartsWith(FilterPrefix) || lastDot < FilterPrefix.Length || !IsFilterCommand(key[(lastDot + 1)..]))
            {
                continue;
            }

            // "filter..clean" is [filter ""]: an empty name cannot be blanked either, so it is refused too.
            var name = key[FilterPrefix.Length..lastDot];
            if (name.IsEmpty || name.Length > MaxDriverNameLength || !IsSafeName(name))
            {
                return Failure("The repository names a git filter driver that Tenet cannot turn off safely.");
            }

            drivers.Add(Encoding.ASCII.GetString(name));
            if (drivers.Count > MaxDrivers)
            {
                return Failure($"The repository names more than {MaxDrivers} git filter drivers; Tenet cannot turn them all off safely.");
            }
        }

        return Result<GitSafety>.Success(new GitSafety(repositoryRoot, [.. drivers], emptyTree));
    }

    // git lists the variable name in lower case, whatever case the config file uses.
    private static bool IsFilterCommand(ReadOnlySpan<byte> variable) =>
        variable.SequenceEqual("clean"u8) || variable.SequenceEqual("process"u8) || variable.SequenceEqual("smudge"u8);

    // ASCII letters, digits, '.', '_' and '-' only: such a name is the same bytes in UTF-8, in argv, under any
    // Unicode normalisation, and contains no '=' (which would end the key of "-c filter.<name>.clean=").
    private static bool IsSafeName(ReadOnlySpan<byte> name)
    {
        foreach (var b in name)
        {
            if (!(char.IsAsciiLetterOrDigit((char)b) || b is (byte)'.' or (byte)'_' or (byte)'-'))
            {
                return false;
            }
        }

        return true;
    }

    private static Result<GitSafety> Failure(string message) =>
        Result<GitSafety>.Failure(new Error(ErrorCode.GitFailed, message));
}
