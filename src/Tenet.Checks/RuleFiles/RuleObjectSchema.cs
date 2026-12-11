using System.Collections.Frozen;
using Tenet.Core.Results;
using YamlDotNet.RepresentationModel;

namespace Tenet.Checks.RuleFiles;

/// <summary>
/// The keys of the pinned ast-grep's rule object (0.51.3) and the shape of each value (SPEC.md §5.3; DECISIONS P3-1 d).
/// Only these keys are accepted, at every level, so a rule file cannot name a utility rule (<c>matches</c>), a file, a
/// library or a command. The value of each key is checked for its shape (scalar, mapping, list, nested rule object);
/// the meaning of a scalar is left to the engine's own validation (T3.2).
/// </summary>
internal static class RuleObjectSchema
{
    private const string UnknownKey =
        "this key is not part of ast-grep's rule object; only its built-in keys are allowed, and `matches` (utility rules) is not.";

    private static readonly FrozenDictionary<string, Func<YamlNode, RuleFileLabel, Error?>> PatternKeys =
        new Dictionary<string, Func<YamlNode, RuleFileLabel, Error?>>(StringComparer.Ordinal)
        {
            ["context"] = Scalar,
            ["selector"] = Scalar,
            ["strictness"] = Scalar,
        }.ToFrozenDictionary(StringComparer.Ordinal);

    private static readonly FrozenDictionary<string, Func<YamlNode, RuleFileLabel, Error?>> NthChildKeys =
        new Dictionary<string, Func<YamlNode, RuleFileLabel, Error?>>(StringComparer.Ordinal)
        {
            ["position"] = Scalar,
            ["reverse"] = Scalar,
            ["ofRule"] = Rule,
        }.ToFrozenDictionary(StringComparer.Ordinal);

    private static readonly FrozenDictionary<string, Func<YamlNode, RuleFileLabel, Error?>> PointKeys =
        new Dictionary<string, Func<YamlNode, RuleFileLabel, Error?>>(StringComparer.Ordinal)
        {
            ["line"] = Scalar,
            ["column"] = Scalar,
        }.ToFrozenDictionary(StringComparer.Ordinal);

    private static readonly FrozenDictionary<string, Func<YamlNode, RuleFileLabel, Error?>> RangeKeys =
        new Dictionary<string, Func<YamlNode, RuleFileLabel, Error?>>(StringComparer.Ordinal)
        {
            ["start"] = (value, label) => Mapping(value, label, PointKeys),
            ["end"] = (value, label) => Mapping(value, label, PointKeys),
        }.ToFrozenDictionary(StringComparer.Ordinal);

    private static readonly FrozenDictionary<string, Func<YamlNode, RuleFileLabel, Error?>> RuleKeys =
        new Dictionary<string, Func<YamlNode, RuleFileLabel, Error?>>(StringComparer.Ordinal)
        {
            ["pattern"] = (value, label) => value is YamlMappingNode pattern
                ? CheckMapping(pattern, label, PatternKeys)
                : Scalar(value, label),
            ["kind"] = Scalar,
            ["regex"] = Scalar,
            ["nthChild"] = (value, label) => value is YamlMappingNode nthChild
                ? CheckMapping(nthChild, label, NthChildKeys)
                : Scalar(value, label),
            ["range"] = (value, label) => Mapping(value, label, RangeKeys),
            ["inside"] = Relational,
            ["has"] = Relational,
            ["precedes"] = Relational,
            ["follows"] = Relational,
            ["all"] = RuleList,
            ["any"] = RuleList,
            ["not"] = Rule,
        }.ToFrozenDictionary(StringComparer.Ordinal);

    // A relational rule (inside, has, precedes, follows) is a rule object that may also say where to stop and which field.
    private static readonly FrozenDictionary<string, Func<YamlNode, RuleFileLabel, Error?>> RelationalKeys =
        new Dictionary<string, Func<YamlNode, RuleFileLabel, Error?>>(RuleKeys, StringComparer.Ordinal)
        {
            ["stopBy"] = (value, label) => value is YamlMappingNode ? Rule(value, label) : Scalar(value, label),
            ["field"] = Scalar,
        }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>Null when <paramref name="rule"/> is an ast-grep rule object made only of its built-in keys; else why not.</summary>
    public static Error? Check(YamlNode rule, RuleFileLabel label) => Rule(rule, label);

    private static Error? Rule(YamlNode value, RuleFileLabel label) => Mapping(value, label, RuleKeys);

    private static Error? Relational(YamlNode value, RuleFileLabel label) => Mapping(value, label, RelationalKeys);

    private static Error? RuleList(YamlNode value, RuleFileLabel label) =>
        value is YamlSequenceNode list
            ? list.Children.Select(item => Rule(item, label)).OfType<Error>().FirstOrDefault()
            : label.InvalidAt(value.Start, "this must be a list of rule objects.");

    private static Error? Scalar(YamlNode value, RuleFileLabel label) =>
        value is YamlScalarNode ? null : label.InvalidAt(value.Start, "this must be a single value, not a mapping or a list.");

    private static Error? Mapping(YamlNode value, RuleFileLabel label, FrozenDictionary<string, Func<YamlNode, RuleFileLabel, Error?>> keys) =>
        value is YamlMappingNode mapping ? CheckMapping(mapping, label, keys) : label.InvalidAt(value.Start, "this must be a mapping.");

    private static Error? CheckMapping(
        YamlMappingNode mapping, RuleFileLabel label, FrozenDictionary<string, Func<YamlNode, RuleFileLabel, Error?>> keys)
    {
        foreach (var (key, value) in mapping.Children)
        {
            if (key is not YamlScalarNode { Value: { } name } || !keys.TryGetValue(name, out var check))
            {
                return label.InvalidAt(key.Start, UnknownKey);
            }

            if (check(value, label) is { } error)
            {
                return error;
            }
        }

        return null;
    }
}
