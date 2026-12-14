using System.Collections.Frozen;
using Tenet.Core.Checks;
using Tenet.Core.Results;

namespace Tenet.Checks.RuleFiles;

/// <summary>
/// The YAML a developer edits in <c>tenet review</c> (SPEC.md §7.7; DECISIONS P3-9 (b), (l)): exactly <c>summary</c>,
/// <c>rationale</c>, <c>files</c>, <c>rule</c> and <c>message</c>, all required. It is read with the YAML rules of a rule
/// file (one mapping, no anchor, alias or tag, bounded nesting) and its rule object with the rule file's schema, so the
/// edit can only hold data. A problem is RuleInvalid and names a position, never a value (R-ERR-5); the values themselves
/// are checked afterwards by the validation of SPEC.md §7.5 step 2.
/// </summary>
public sealed class CandidateEditDocument : ICandidateEditDocument
{
    // The root mapping holds the rule object here; in a rule file `check` sits in between, so this never allows a deeper
    // rule object than a rule file does once the candidate parser checks it.
    private const int MaxDepth = RuleFileLimits.MaxNestingDepth - 1;

    private const string NotOneMapping =
        "the edited rule must be exactly one YAML document, a mapping of summary, rationale, files, rule and message.";

    private static readonly FrozenSet<string> Keys =
        new[] { "summary", "rationale", "files", "rule", "message" }.ToFrozenSet(StringComparer.Ordinal);

    /// <inheritdoc />
    public string Write(string ruleId, string language, CandidateEdit edit)
    {
        ArgumentNullException.ThrowIfNull(edit);
        if (!RuleId.IsValid(ruleId) || !AstGrepLanguages.Names.Contains(language, StringComparer.Ordinal))
        {
            throw new ArgumentException("The rule id must be a slug and the language a canonical ast-grep name.", nameof(ruleId));
        }

        return $"# tenet review: rule candidate {ruleId}, language {language} (neither can be edited).\n"
            + "# Edit summary, rationale, files, rule and message, then save and close the editor.\n"
            + RuleFileWriter.WriteEdit(edit);
    }

    /// <inheritdoc />
    public Result<CandidateEdit> Read(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var label = RuleFileLabel.ForEdit();

        // An editor may save with a byte order mark, as for rule files (DECISIONS P3-1 p).
        var document = RuleYamlDocument.Load(text.StartsWith('﻿') ? text[1..] : text, label, MaxDepth, NotOneMapping);
        if (!document.IsSuccess)
        {
            return Result<CandidateEdit>.Failure(document.Error);
        }

        var root = document.Value;
        var reader = new RuleFieldReader(label);
        var fields = reader.Fields(root, "the edited rule", Keys);
        var summary = reader.Prose(reader.Required(fields, root, "summary"), "summary", Unchecked);
        var rationale = reader.Prose(reader.Required(fields, root, "rationale"), "rationale", Unchecked);
        var files = reader.List(reader.Required(fields, root, "files"), "files", 1, RuleFileLimits.MaxGlobs)
            .Select(glob => reader.Text(glob, "files", Unchecked))
            .ToList();
        var ruleNode = reader.Required(fields, root, "rule");
        var message = reader.Prose(reader.Required(fields, root, "message"), "message", Unchecked);
        if (reader.Error is { } error)
        {
            return Result<CandidateEdit>.Failure(error);
        }

        if (RuleObjectSchema.Check(ruleNode!, label) is { } invalid)
        {
            return Result<CandidateEdit>.Failure(invalid);
        }

        var rule = RuleObjectJson.ToJson(ruleNode!, label);
        return rule.IsSuccess
            ? Result<CandidateEdit>.Success(new CandidateEdit(summary, rationale, files, rule.Value, message))
            : Result<CandidateEdit>.Failure(rule.Error);
    }

    // The field rules of SPEC.md §5.3 run later, in the validation ladder, on the redacted values.
    private static string? Unchecked(string text) => null;
}
