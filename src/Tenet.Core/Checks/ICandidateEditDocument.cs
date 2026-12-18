using System.Text.Json;
using Tenet.Core.Results;

namespace Tenet.Core.Checks;

/// <summary>
/// The YAML document a developer edits in <c>tenet review</c> (SPEC.md §6, §7.7; DECISIONS P3-9 (b), (l)): exactly a
/// candidate's editable fields. Reading is data only, with the YAML rules of a rule file (§5.3); a problem is RuleInvalid
/// and names a position, never a value (R-ERR-5). The field values themselves are checked later, by the validation of
/// §7.5 step 2.
/// </summary>
public interface ICandidateEditDocument
{
    /// <summary>The text of the document for <paramref name="edit"/>, with the fixed rule id and language in a comment.</summary>
    string Write(string ruleId, string language, CandidateEdit edit);

    /// <summary>The fields of the edited <paramref name="text"/>, or RuleInvalid.</summary>
    Result<CandidateEdit> Read(string text);
}

/// <summary>
/// A candidate's editable fields (DECISIONS P3-9 (b)): summary, rationale, file globs, the ast-grep rule object as a JSON
/// tree, and the message.
/// </summary>
public sealed record CandidateEdit(string Summary, string Rationale, IReadOnlyList<string> Files, JsonElement Rule, string Message);
