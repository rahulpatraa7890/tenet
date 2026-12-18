using System.Collections.Frozen;
using System.Text.RegularExpressions;

namespace Tenet.Core.Checks;

/// <summary>
/// A rule id (SPEC.md §5.3; DECISIONS P3-1 f, G3-b): a slug of at most 64 characters that is not a Windows device name,
/// because it becomes the file name <c>&lt;id&gt;.yml</c> and <c>nul.yml</c> can open a device on Windows, and that is not
/// made only of digits, because <c>tenet backtest</c> reads an argument of only digits as a candidate id.
/// </summary>
public static partial class RuleId
{
    /// <summary>The longest rule id.</summary>
    public const int MaxLength = 64;

    private static readonly FrozenSet<string> DeviceNames = new[]
    {
        "con", "prn", "aux", "nul",
        "com1", "com2", "com3", "com4", "com5", "com6", "com7", "com8", "com9",
        "lpt1", "lpt2", "lpt3", "lpt4", "lpt5", "lpt6", "lpt7", "lpt8", "lpt9",
    }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>True when <paramref name="id"/> is a valid rule id (also used for pack names and source rules).</summary>
    public static bool IsValid(string id) =>
        id.Length <= MaxLength && SlugPattern().IsMatch(id) && !DigitsPattern().IsMatch(id) && !DeviceNames.Contains(id);

    [GeneratedRegex(@"\A[a-z0-9]+(-[a-z0-9]+)*\z", RegexOptions.CultureInvariant)]
    private static partial Regex SlugPattern();

    [GeneratedRegex(@"\A[0-9]+\z", RegexOptions.CultureInvariant)]
    private static partial Regex DigitsPattern();
}
