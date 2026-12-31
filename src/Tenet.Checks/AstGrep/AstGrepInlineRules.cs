using System.Text;
using System.Text.Json;
using Tenet.Core.Checks;

namespace Tenet.Checks.AstGrep;

/// <summary>
/// Builds ast-grep's <c>--inline-rules</c> text (SPEC.md §7.8; DECISIONS P3-2 d): each rule is one line of JSON (which
/// YAML reads as it is) holding only <c>id</c>, <c>language</c>, <c>files</c> and <c>rule</c>, plus <c>fix</c> when given, and rules are separated
/// by <c>---</c> lines. JSON escapes every line break, so nothing in a rule file can add a key or start another rule.
/// </summary>
internal static class AstGrepInlineRules
{
    /// <summary>The text between two rules.</summary>
    public const string Separator = "\n---\n";

    /// <summary>The <c>--inline-rules</c> text for rules already written as lines.</summary>
    public static string Join(IEnumerable<string> lines) => string.Join(Separator, lines);

    /// <summary>One rule as one line of JSON, with its <c>fix</c> when the rule carries one (SPEC.md §7.8 step 2; DECISIONS T4.3-6).</summary>
    public static string Line(RuleCheck rule) => Line(rule, rule.Fix);

    /// <summary>
    /// One rule as one line of JSON, with <paramref name="fix"/> as its <c>fix</c> template when given (SPEC.md §7.19): a
    /// JSON string, so it is plain text and cannot add a key either. The fix applier passes its fix here; a check run passes the rule's own.
    /// </summary>
    public static string Line(RuleCheck rule, string? fix)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("id", rule.RuleId);
            writer.WriteString("language", rule.Language);
            writer.WriteStartArray("files");
            foreach (var glob in rule.Files)
            {
                writer.WriteStringValue(glob);
            }

            writer.WriteEndArray();
            writer.WritePropertyName("rule");
            rule.Rule.WriteTo(writer);
            if (fix is not null)
            {
                writer.WriteString("fix", fix);
            }

            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
    }
}
