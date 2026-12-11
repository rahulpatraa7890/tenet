using System.Globalization;
using Tenet.Core.Results;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace Tenet.Checks.RuleFiles;

/// <summary>
/// Reads the fixed fields of one rule file and keeps the first problem found (SPEC.md §5.3). After a problem every read
/// returns an empty value, so the parser reads on without branching and reports that first problem. Errors name a
/// position and a field of the format, never a value or a key from the file (R-ERR-5).
/// </summary>
internal sealed class RuleFieldReader(RuleFileLabel label)
{
    /// <summary>The first problem, or null when every read so far was valid.</summary>
    public Error? Error { get; private set; }

    public RuleFileLabel Label => label;

    /// <summary>Records <paramref name="problem"/> at <paramref name="mark"/> unless a problem was already found.</summary>
    public void Fail(Mark mark, string problem) => Error ??= label.InvalidAt(mark, problem);

    /// <summary>Records <paramref name="error"/> unless a problem was already found.</summary>
    public void Fail(Error error) => Error ??= error;

    /// <summary>
    /// The fields of <paramref name="node"/>, which must be a mapping whose keys are all in <paramref name="allowed"/>;
    /// <paramref name="what"/> names it in the error (for example <c>check</c>).
    /// </summary>
    public IReadOnlyDictionary<string, YamlNode> Fields(YamlNode? node, string what, IReadOnlySet<string> allowed)
    {
        var fields = new Dictionary<string, YamlNode>(StringComparer.Ordinal);
        if (Error is not null || node is null)
        {
            return fields;
        }

        if (node is not YamlMappingNode mapping)
        {
            Fail(node.Start, $"'{what}' must be a mapping.");
            return fields;
        }

        foreach (var (key, value) in mapping.Children)
        {
            if (key is not YamlScalarNode { Value: { } name } || !allowed.Contains(name))
            {
                Fail(key.Start, $"unknown key in '{what}'. A rule file holds only the fields of SPEC.md §5.3 (FR-19).");
                return fields;
            }

            fields[name] = value;
        }

        return fields;
    }

    /// <summary>The field <paramref name="name"/>, or null (and a problem) when it is missing.</summary>
    public YamlNode? Required(IReadOnlyDictionary<string, YamlNode> fields, YamlNode? owner, string name)
    {
        if (Error is null && !fields.ContainsKey(name))
        {
            Fail(owner?.Start ?? Mark.Empty, $"the required field '{name}' is missing.");
        }

        return fields.GetValueOrDefault(name);
    }

    /// <summary>The text of a scalar field, or empty (and a problem) when it is a mapping or a list.</summary>
    public string Scalar(YamlNode? node, string name)
    {
        if (Error is not null || node is null)
        {
            return string.Empty;
        }

        if (node is YamlScalarNode { Value: var value })
        {
            return value ?? string.Empty;
        }

        Fail(node.Start, $"'{name}' must be a single value, not a mapping or a list.");
        return string.Empty;
    }

    /// <summary>A text field checked by <paramref name="check"/>, which returns the problem or null.</summary>
    public string Text(YamlNode? node, string name, Func<string, string?> check)
    {
        var text = Scalar(node, name);
        if (Error is null && node is not null && check(text) is { } problem)
        {
            Fail(node.Start, $"'{name}' {problem}");
        }

        return text;
    }

    /// <summary>
    /// A text field written for people (summary, rationale, message, fix, a name), checked by <paramref name="check"/>.
    /// It must be a YAML string: a plain <c>null</c>, <c>true</c> or number is refused rather than read as its text
    /// (DECISIONS P3-1 p).
    /// </summary>
    public string Prose(YamlNode? node, string name, Func<string, string?> check)
    {
        if (Error is null && node is YamlScalarNode scalar && YamlScalars.KindOf(scalar) != YamlScalarKind.String)
        {
            Fail(node.Start, $"'{name}' must be text; quote a value that reads as a number, true, false or null.");
        }

        return Text(node, name, check);
    }

    /// <summary>A plain integer from <paramref name="min"/> to <paramref name="max"/>.</summary>
    public int Integer(YamlNode? node, string name, int min, int max)
    {
        if (Error is not null || node is null)
        {
            return 0;
        }

        if (node is YamlScalarNode scalar
            && YamlScalars.KindOf(scalar) == YamlScalarKind.Integer
            && int.TryParse(scalar.Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value)
            && value >= min && value <= max)
        {
            return value;
        }

        Fail(node.Start, FormattableString.Invariant($"'{name}' must be a whole number from {min} to {max}."));
        return 0;
    }

    /// <summary>The items of a list field holding <paramref name="min"/> to <paramref name="max"/> items.</summary>
    public IReadOnlyList<YamlNode> List(YamlNode? node, string name, int min, int max)
    {
        if (Error is not null || node is null)
        {
            return [];
        }

        if (node is YamlSequenceNode { Children: var items } && items.Count >= min && items.Count <= max)
        {
            return [.. items];
        }

        Fail(node.Start, FormattableString.Invariant($"'{name}' must be a list of {min} to {max} entries."));
        return [];
    }
}
