using System.Collections.Frozen;
using System.Text;
using Tenet.Checks.RuleFiles;
using Tenet.Core.Checks;
using Tenet.Core.Results;
using YamlDotNet.RepresentationModel;

namespace Tenet.Checks.RuleTests;

/// <summary>
/// Parses and validates the text of one rule test file (SPEC.md §5.4; FR-18, FR-19; DECISIONS P3-3 a). The file is data
/// only, read like a rule file: exactly <c>id</c>, <c>valid</c> and <c>invalid</c>, one document, no anchor, alias or tag.
/// Each case is a non-empty string of at most 64 KiB of UTF-8 that holds no control character other than line feed,
/// carriage return and tab. Anything else is a config error and the file is not loaded.
/// </summary>
internal static class RuleTestFileParser
{
    private static readonly FrozenSet<string> TopKeys = new[] { "id", "valid", "invalid" }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>
    /// The test file in <paramref name="text"/>, read from <c>.tenet/rules/tests/&lt;<paramref name="id"/>&gt;.test.yml</c>;
    /// the file's <c>id</c> must equal <paramref name="id"/>, a slug the caller has checked.
    /// </summary>
    public static Result<RuleTestFile> Parse(string text, string id)
    {
        var label = RuleFileLabel.ForTests(id);

        // A byte order mark at the very start is dropped, as in a rule file.
        var document = RuleYamlDocument.Load(text.StartsWith('﻿') ? text[1..] : text, label);
        if (!document.IsSuccess)
        {
            return Result<RuleTestFile>.Failure(document.Error);
        }

        var root = document.Value;
        var reader = new RuleFieldReader(label);
        var top = reader.Fields(root, "the rule test file", TopKeys);
        var fileId = reader.Scalar(reader.Required(top, root, "id"), "id");
        if (reader.Error is null && fileId != id)
        {
            reader.Fail(top["id"].Start, "'id' must equal the file name without '.test.yml'.");
        }

        var valid = Cases(reader, reader.Required(top, root, "valid"), "valid", 0);
        var invalid = Cases(reader, reader.Required(top, root, "invalid"), "invalid", RuleTestFileLimits.MinInvalidCases);

        return reader.Error is { } error
            ? Result<RuleTestFile>.Failure(error)
            : Result<RuleTestFile>.Success(new RuleTestFile(id, valid, invalid));
    }

    /// <summary>A list of test cases with the limits of SPEC.md §5.4, in a rule test file or a rule pack (§5.8).</summary>
    internal static List<string> Cases(RuleFieldReader reader, YamlNode? node, string name, int min) =>
        [.. reader.List(node, name, min, RuleTestFileLimits.MaxCases).Select(item => reader.Prose(item, name, CheckCase))];

    // Code may span lines and hold tabs and Windows line ends; any other control character could hide text.
    private static string? CheckCase(string text) =>
        text.Length == 0 ? "must not be an empty case."
        : Encoding.UTF8.GetByteCount(text) > RuleTestFileLimits.MaxCaseBytes
            ? FormattableString.Invariant($"must be at most {RuleTestFileLimits.MaxCaseBytes} bytes of UTF-8 per case.")
        : text.Any(character => char.IsControl(character) && character is not ('\n' or '\r' or '\t'))
            ? "must hold no control character other than line feed, carriage return and tab."
        : null;
}
