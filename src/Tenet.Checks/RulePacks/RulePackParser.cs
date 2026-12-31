using System.Collections.Frozen;
using System.Globalization;
using Tenet.Checks.RuleFiles;
using Tenet.Checks.RuleTests;
using Tenet.Core.Checks;
using Tenet.Core.Results;
using YamlDotNet.RepresentationModel;

namespace Tenet.Checks.RulePacks;

/// <summary>
/// Parses and validates the text of a rule pack (SPEC.md §5.8; FR-25, FR-19; DECISIONS P3-13 (4), (7)). The pack is
/// untrusted data, read with the same parts as a rule file: one YAML document, no anchor, alias or tag, at most 32
/// nesting levels; each rule's fields with the rules of §5.3 and its test cases with those of §5.4. A problem outside the
/// items of <c>rules</c> makes the pack unreadable; a problem inside one item refuses only that rule. No error echoes a
/// value or a key from the text (R-ERR-5).
/// </summary>
internal static class RulePackParser
{
    private const string DateFormat = "yyyy-MM-dd";

    private const string NotOneMapping =
        "the pack must hold exactly one YAML document, a mapping of version, name, exported_at and rules.";

    private const string NotASlug =
        "must be a slug of lowercase letters, digits and single dashes, at most 64 characters, not only digits and not a Windows device name.";

    private static readonly FrozenSet<string> TopKeys = new[] { "version", "name", "exported_at", "rules" }.ToFrozenSet(StringComparer.Ordinal);

    private static readonly FrozenSet<string> RuleKeys =
        new[] { "id", "summary", "rationale", "check", "message", "tests" }.ToFrozenSet(StringComparer.Ordinal);

    private static readonly FrozenSet<string> TestKeys = new[] { "valid", "invalid" }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>The pack in <paramref name="text"/>, or ConfigInvalid when it cannot be read at all.</summary>
    public static Result<RulePackContents> Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var label = RuleFileLabel.ForPack();

        // A byte order mark at the very start is dropped, as in a rule file.
        var document = RuleYamlDocument.Load(text.StartsWith('\uFEFF') ? text[1..] : text, label, RulePackLimits.MaxNestingDepth, NotOneMapping);
        if (!document.IsSuccess)
        {
            return Result<RulePackContents>.Failure(document.Error);
        }

        var root = document.Value;
        var reader = new RuleFieldReader(label);
        var top = reader.Fields(root, "the rule pack", TopKeys);
        var version = reader.Required(top, root, "version");
        if (reader.Error is null && !(version is YamlScalarNode scalar
            && YamlScalars.KindOf(scalar) == YamlScalarKind.Integer && scalar.Value == RulePackLimits.Version))
        {
            reader.Fail(version!.Start, "'version' must be 1, the only rule pack version.");
        }

        var name = reader.Prose(reader.Required(top, root, "name"), "name", value => RuleId.IsValid(value) ? null : NotASlug);
        reader.Text(reader.Required(top, root, "exported_at"), "exported_at", value => IsDate(value) ? null : "must be a date written yyyy-MM-dd.");
        var rules = reader.List(reader.Required(top, root, "rules"), "rules", 1, RulePackLimits.MaxRules);

        return reader.Error is { } error
            ? Result<RulePackContents>.Failure(error)
            : Result<RulePackContents>.Success(new RulePackContents(name, [.. rules.Select((node, index) => Entry(node, index + 1, label))]));
    }

    // One item of `rules`: the rule, or the first problem found in it.
    private static RulePackEntry Entry(YamlNode node, int position, RuleFileLabel label)
    {
        var reader = new RuleFieldReader(label);
        var fields = reader.Fields(node, "rule", RuleKeys);
        var id = reader.Text(reader.Required(fields, node, "id"), "id", value => RuleId.IsValid(value) ? null : NotASlug);
        var summary = reader.Prose(reader.Required(fields, node, "summary"), "summary", RuleTextRules.OneLine(RuleFileLimits.MaxSummary));
        var rationale = reader.Prose(reader.Required(fields, node, "rationale"), "rationale", RuleTextRules.LongText(RuleFileLimits.MaxRationale));
        var (check, fix) = RuleFileParser.ReadCheck(reader, reader.Required(fields, node, "check"), id);
        var message = reader.Prose(reader.Required(fields, node, "message"), "message", RuleTextRules.LongText(RuleFileLimits.MaxMessage));
        var testsNode = reader.Required(fields, node, "tests");
        var tests = reader.Fields(testsNode, "tests", TestKeys);
        var valid = RuleTestFileParser.Cases(reader, reader.Required(tests, testsNode, "valid"), "valid", 0);
        var invalid = RuleTestFileParser.Cases(reader, reader.Required(tests, testsNode, "invalid"), "invalid", RuleTestFileLimits.MinInvalidCases);

        return reader.Error is { } error
            ? new RulePackEntry(position, SlugId(node), null, error.Message)
            : new RulePackEntry(position, id, new PackedRule(id, summary, rationale, check!, fix, message, valid, invalid), null);
    }

    // The item's id, shown with a refusal only when it is a slug: then it holds nothing but letters, digits and dashes.
    private static string? SlugId(YamlNode node) =>
        node is YamlMappingNode mapping
        && mapping.Children.TryGetValue(new YamlScalarNode("id"), out var value)
        && value is YamlScalarNode { Value: { } id }
        && RuleId.IsValid(id)
            ? id
            : null;

    private static bool IsDate(string text) =>
        DateOnly.TryParseExact(text, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out _);
}
