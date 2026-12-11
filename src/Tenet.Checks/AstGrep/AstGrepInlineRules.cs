using System.Text;
using System.Text.Json;
using Tenet.Core.Checks;

namespace Tenet.Checks.AstGrep;

/// <summary>
/// Builds ast-grep's <c>--inline-rules</c> text (SPEC.md §7.8; DECISIONS P3-2 d): each rule is one line of JSON (which
/// YAML reads as it is) holding only <c>id</c>, <c>language</c>, <c>files</c> and <c>rule</c>, and rules are separated
/// by <c>---</c> lines. JSON escapes every line break, so nothing in a rule file can add a key or start another rule.
/// </summary>
internal static class AstGrepInlineRules
{
    private const string Separator = "\n---\n";

    public static string Build(IReadOnlyList<RuleCheck> rules) => string.Join(Separator, rules.Select(Line));

    private static string Line(RuleCheck rule)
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
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
    }
}
