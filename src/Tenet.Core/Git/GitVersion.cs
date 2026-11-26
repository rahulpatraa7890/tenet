using System.Globalization;
using System.Text.RegularExpressions;

namespace Tenet.Core.Git;

/// <summary>The git version Tenet needs (SPEC.md §7.13) and the reading of <c>git --version</c>.</summary>
public static partial class GitVersion
{
    /// <summary>The oldest git Tenet runs: 2.45, the first with <c>--no-lazy-fetch</c> (SPEC.md §7.13).</summary>
    public static Version Minimum { get; } = new(2, 45);

    /// <summary>
    /// The version in git's answer to <c>--version</c> (<c>git version 2.47.1</c>, <c>git version 2.45.0.windows.1</c>,
    /// <c>git version 2.50.1 (Apple Git-155)</c>); a missing patch number is 0. Null when the answer is not a version.
    /// </summary>
    public static Version? Parse(string answer)
    {
        var match = Answer().Match(answer);
        if (!match.Success)
        {
            return null;
        }

        static int Number(Group group) =>
            group.Success ? int.Parse(group.Value, NumberStyles.None, CultureInfo.InvariantCulture) : 0;

        return new Version(Number(match.Groups["major"]), Number(match.Groups["minor"]), Number(match.Groups["patch"]));
    }

    // At most six digits per part, so the numbers always fit in an int.
    [GeneratedRegex(@"\Agit version (?<major>[0-9]{1,6})\.(?<minor>[0-9]{1,6})(?:\.(?<patch>[0-9]{1,6}))?", RegexOptions.CultureInvariant)]
    private static partial Regex Answer();
}
