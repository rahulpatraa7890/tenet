using Tenet.Core.Domain;

namespace Tenet.Core.Checks;

/// <summary>The text of each <see cref="RuleMode"/> in rule files and the <c>rules</c> index (SPEC.md §4.1, §5.3).</summary>
public static class RuleModes
{
    private static readonly (RuleMode Mode, string Text)[] Texts =
    [
        (RuleMode.Off, "off"),
        (RuleMode.Shadow, "shadow"),
        (RuleMode.Warn, "warn"),
        (RuleMode.Block, "block"),
    ];

    /// <summary>The text of <paramref name="mode"/>.</summary>
    public static string ToText(RuleMode mode) => Texts.Single(entry => entry.Mode == mode).Text;

    /// <summary>The mode written as <paramref name="text"/> (exact, lowercase), or null when it is none.</summary>
    public static RuleMode? Parse(string text) =>
        Texts.Where(entry => entry.Text == text).Select(entry => (RuleMode?)entry.Mode).FirstOrDefault();
}
