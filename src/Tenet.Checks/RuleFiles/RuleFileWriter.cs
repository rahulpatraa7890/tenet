using System.Collections.Frozen;
using System.Globalization;
using System.Text.Json;
using Tenet.Core.Checks;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;

namespace Tenet.Checks.RuleFiles;

/// <summary>
/// Writes a rule as the text of its rule file (SPEC.md §5.3; DECISIONS P3-1 n, o): the fields in the order of the §5.3
/// table, and the rule object from its JSON tree with every scalar's type kept. A string that would read back as a
/// number, boolean or null is quoted; a number, boolean or null is written plain. Events are emitted directly, so no
/// reflection is used (R-AOT-2) and nothing but these fields can be written.
/// </summary>
internal static class RuleFileWriter
{
    // The fields of each learned_from kind after its `kind` (SPEC.md §5.3), one row per kind.
    private static readonly FrozenDictionary<string, Action<Emitter, RuleOrigin>> OriginFields =
        new Dictionary<string, Action<Emitter, RuleOrigin>>(StringComparer.Ordinal)
        {
            [SilentGitOrigin.KindText] = (emitter, origin) =>
            {
                Key(emitter, "commits");
                FlowList(emitter, ((SilentGitOrigin)origin).Commits);
            },
            [ChatOrigin.KindText] = (emitter, origin) => Field(emitter, "session", ((ChatOrigin)origin).Session),
            [WordsOrigin.KindText] = (emitter, origin) => Field(emitter, "by", ((WordsOrigin)origin).By),
            [ImportedOrigin.KindText] = (emitter, origin) =>
            {
                var imported = (ImportedOrigin)origin;
                Field(emitter, "pack", imported.Pack);
                Field(emitter, "source_rule", imported.SourceRule);
            },
        }.ToFrozenDictionary(StringComparer.Ordinal);

    public static string Write(RuleFile rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        using var text = new StringWriter(CultureInfo.InvariantCulture) { NewLine = "\n" };
        var emitter = new Emitter(text, EmitterSettings.Default.WithNewLine("\n"));
        emitter.Emit(new StreamStart());
        emitter.Emit(new DocumentStart(null, null, isImplicit: true));
        emitter.Emit(BlockMapping());
        Field(emitter, "id", rule.Id);
        Field(emitter, "summary", rule.Summary);
        Field(emitter, "rationale", rule.Rationale);
        Field(emitter, "mode", RuleModes.ToText(rule.Mode));
        Key(emitter, "learned_from");
        emitter.Emit(new SequenceStart(AnchorName.Empty, TagName.Empty, isImplicit: true, SequenceStyle.Block));
        foreach (var origin in rule.LearnedFrom)
        {
            WriteOrigin(emitter, origin);
        }

        emitter.Emit(new SequenceEnd());
        Key(emitter, "backtest");
        emitter.Emit(BlockMapping());
        Key(emitter, "past_catches");
        Plain(emitter, rule.Backtest.PastCatches.ToString(CultureInfo.InvariantCulture));
        Key(emitter, "current_hits");
        Plain(emitter, rule.Backtest.CurrentHits.ToString(CultureInfo.InvariantCulture));
        emitter.Emit(new MappingEnd());
        Field(emitter, "approved_by", rule.ApprovedBy);
        Field(emitter, "approved_at", rule.ApprovedAt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        Key(emitter, "check");
        emitter.Emit(BlockMapping());
        Field(emitter, "engine", "ast-grep");
        Field(emitter, "language", rule.Check.Language);
        Key(emitter, "files");
        FlowList(emitter, rule.Check.Files);
        Key(emitter, "rule");
        WriteJson(emitter, rule.Check.Rule);
        if (rule.Fix is { } fix)
        {
            Field(emitter, "fix", fix);
        }

        emitter.Emit(new MappingEnd());
        Field(emitter, "message", rule.Message);
        emitter.Emit(new MappingEnd());
        emitter.Emit(new DocumentEnd(isImplicit: true));
        emitter.Emit(new StreamEnd());
        return text.ToString();
    }

    /// <summary>
    /// The editable fields of a candidate as YAML (SPEC.md §7.7; DECISIONS P3-9 (l)), written with the rules of a rule file:
    /// the rule object from its JSON tree with every scalar's type kept.
    /// </summary>
    public static string WriteEdit(CandidateEdit edit)
    {
        ArgumentNullException.ThrowIfNull(edit);
        using var text = new StringWriter(CultureInfo.InvariantCulture) { NewLine = "\n" };
        var emitter = new Emitter(text, EmitterSettings.Default.WithNewLine("\n"));
        emitter.Emit(new StreamStart());
        emitter.Emit(new DocumentStart(null, null, isImplicit: true));
        emitter.Emit(BlockMapping());
        Field(emitter, "summary", edit.Summary);
        Field(emitter, "rationale", edit.Rationale);
        Key(emitter, "files");
        FlowList(emitter, edit.Files);
        Key(emitter, "rule");
        WriteJson(emitter, edit.Rule);
        Field(emitter, "message", edit.Message);
        emitter.Emit(new MappingEnd());
        emitter.Emit(new DocumentEnd(isImplicit: true));
        emitter.Emit(new StreamEnd());
        return text.ToString();
    }

    private static void WriteOrigin(Emitter emitter, RuleOrigin origin)
    {
        emitter.Emit(BlockMapping());
        Field(emitter, "kind", origin.Kind);
        OriginFields[origin.Kind](emitter, origin);
        emitter.Emit(new MappingEnd());
    }

    internal static void WriteJson(Emitter emitter, JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                emitter.Emit(BlockMapping());
                foreach (var property in element.EnumerateObject())
                {
                    Text(emitter, property.Name);
                    WriteJson(emitter, property.Value);
                }

                emitter.Emit(new MappingEnd());
                break;
            case JsonValueKind.Array:
                emitter.Emit(new SequenceStart(AnchorName.Empty, TagName.Empty, isImplicit: true, SequenceStyle.Block));
                foreach (var item in element.EnumerateArray())
                {
                    WriteJson(emitter, item);
                }

                emitter.Emit(new SequenceEnd());
                break;
            case JsonValueKind.String:
                Text(emitter, element.GetString()!);
                break;
            case JsonValueKind.Number:
                Plain(emitter, element.GetRawText());
                break;
            case JsonValueKind.True:
                Plain(emitter, "true");
                break;
            case JsonValueKind.False:
                Plain(emitter, "false");
                break;
            case JsonValueKind.Null:
                Plain(emitter, "null");
                break;
            default:
                throw new ArgumentException("A rule object holds an undefined JSON value.", nameof(element));
        }
    }

    internal static MappingStart BlockMapping() => new(AnchorName.Empty, TagName.Empty, isImplicit: true, MappingStyle.Block);

    internal static void Field(Emitter emitter, string key, string value)
    {
        Key(emitter, key);
        Text(emitter, value);
    }

    internal static void Key(Emitter emitter, string key) => Plain(emitter, key);

    internal static void FlowList(Emitter emitter, IReadOnlyList<string> items)
    {
        emitter.Emit(new SequenceStart(AnchorName.Empty, TagName.Empty, isImplicit: true, SequenceStyle.Flow));
        foreach (var item in items)
        {
            Text(emitter, item);
        }

        emitter.Emit(new SequenceEnd());
    }

    // Text with a line break is a literal block where the emitter allows one (it falls back to a double-quoted scalar);
    // text that would read back as another type is double-quoted; the emitter chooses for the rest.
    private static void Text(Emitter emitter, string value)
    {
        var style = value.Contains('\n', StringComparison.Ordinal) ? ScalarStyle.Literal
            : YamlScalars.KindOfPlain(value) != YamlScalarKind.String ? ScalarStyle.DoubleQuoted
            : ScalarStyle.Any;
        emitter.Emit(new Scalar(AnchorName.Empty, TagName.Empty, value, style, isPlainImplicit: true, isQuotedImplicit: true));
    }

    internal static void Plain(Emitter emitter, string value) =>
        emitter.Emit(new Scalar(AnchorName.Empty, TagName.Empty, value, ScalarStyle.Plain, isPlainImplicit: true, isQuotedImplicit: true));
}
