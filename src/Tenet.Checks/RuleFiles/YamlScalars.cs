using System.Text.RegularExpressions;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace Tenet.Checks.RuleFiles;

/// <summary>
/// Resolves the type of a YAML scalar by the YAML 1.2 core schema (DECISIONS P3-1 o): a quoted or block scalar is always
/// a string; a plain one is null, a boolean, an integer (decimal, <c>0o</c> octal or <c>0x</c> hex), a float (including
/// <c>.inf</c> and <c>.nan</c>) or else a string. The writer uses the same rules to know when a string must be quoted.
/// </summary>
internal static partial class YamlScalars
{
    public static YamlScalarKind KindOf(YamlScalarNode scalar) =>
        scalar.Style is ScalarStyle.Plain or ScalarStyle.Any ? KindOfPlain(scalar.Value ?? string.Empty) : YamlScalarKind.String;

    /// <summary>The type <paramref name="text"/> would have when written as a plain scalar.</summary>
    public static YamlScalarKind KindOfPlain(string text) =>
        NullPattern().IsMatch(text) ? YamlScalarKind.Null
        : BooleanPattern().IsMatch(text) ? YamlScalarKind.Boolean
        : IntegerPattern().IsMatch(text) ? YamlScalarKind.Integer
        : FloatPattern().IsMatch(text) ? YamlScalarKind.Float
        : YamlScalarKind.String;

    [GeneratedRegex(@"\A(~|null|Null|NULL|)\z", RegexOptions.CultureInvariant)]
    private static partial Regex NullPattern();

    [GeneratedRegex(@"\A(true|True|TRUE|false|False|FALSE)\z", RegexOptions.CultureInvariant)]
    private static partial Regex BooleanPattern();

    [GeneratedRegex(@"\A([-+]?[0-9]+|0o[0-7]+|0x[0-9a-fA-F]+)\z", RegexOptions.CultureInvariant)]
    private static partial Regex IntegerPattern();

    [GeneratedRegex(@"\A([-+]?(\.[0-9]+|[0-9]+(\.[0-9]*)?)([eE][-+]?[0-9]+)?|[-+]?\.(inf|Inf|INF)|\.(nan|NaN|NAN))\z", RegexOptions.CultureInvariant)]
    private static partial Regex FloatPattern();
}
