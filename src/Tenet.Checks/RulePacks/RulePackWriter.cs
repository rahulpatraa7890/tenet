using System.Globalization;
using System.Text.Json;
using Tenet.Checks.RuleFiles;
using Tenet.Checks.RuleTests;
using Tenet.Core.Checks;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;

namespace Tenet.Checks.RulePacks;

/// <summary>
/// Writes a rule pack as text (SPEC.md §5.8; FR-25): <c>version</c>, <c>name</c>, <c>exported_at</c>, then each rule with
/// its fields in the order of §5.8 and its cases. It shares the rule file writer's scalar rules (a string that would read
/// back as another type is quoted; the rule object keeps its JSON types) and the rule test writer's case styles. Events
/// are emitted directly, so no reflection is used (R-AOT-2) and nothing but these fields can be written.
/// </summary>
internal static class RulePackWriter
{
    public static string Write(RulePack pack)
    {
        ArgumentNullException.ThrowIfNull(pack);
        using var text = new StringWriter(CultureInfo.InvariantCulture) { NewLine = "\n" };
        var emitter = new Emitter(text, EmitterSettings.Default.WithNewLine("\n"));
        emitter.Emit(new StreamStart());
        emitter.Emit(new DocumentStart(null, null, isImplicit: true));
        emitter.Emit(RuleFileWriter.BlockMapping());
        RuleFileWriter.Key(emitter, "version");
        RuleFileWriter.Plain(emitter, RulePackLimits.Version);
        RuleFileWriter.Field(emitter, "name", pack.Name);
        RuleFileWriter.Field(emitter, "exported_at", pack.ExportedAt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        RuleFileWriter.Key(emitter, "rules");
        emitter.Emit(new SequenceStart(AnchorName.Empty, TagName.Empty, isImplicit: true, SequenceStyle.Block));
        foreach (var rule in pack.Rules)
        {
            WriteRule(emitter, rule);
        }

        emitter.Emit(new SequenceEnd());
        emitter.Emit(new MappingEnd());
        emitter.Emit(new DocumentEnd(isImplicit: true));
        emitter.Emit(new StreamEnd());
        return text.ToString();
    }

    /// <summary>
    /// True when <paramref name="expected"/> and <paramref name="actual"/> have the same content, the rule object compared
    /// as a JSON tree with its value types; the store uses it to refuse text that would read back as another pack.
    /// </summary>
    public static bool Same(PackedRule expected, PackedRule actual)
    {
        ArgumentNullException.ThrowIfNull(expected);
        ArgumentNullException.ThrowIfNull(actual);
        return (expected.Id, expected.Summary, expected.Rationale, expected.Fix, expected.Message)
                == (actual.Id, actual.Summary, actual.Rationale, actual.Fix, actual.Message)
            && expected.Check.RuleId == actual.Check.RuleId
            && expected.Check.Language == actual.Check.Language
            && expected.Check.Files.SequenceEqual(actual.Check.Files, StringComparer.Ordinal)
            && JsonElement.DeepEquals(expected.Check.Rule, actual.Check.Rule)
            && expected.Valid.SequenceEqual(actual.Valid, StringComparer.Ordinal)
            && expected.Invalid.SequenceEqual(actual.Invalid, StringComparer.Ordinal);
    }

    private static void WriteRule(Emitter emitter, PackedRule rule)
    {
        emitter.Emit(RuleFileWriter.BlockMapping());
        RuleFileWriter.Field(emitter, "id", rule.Id);
        RuleFileWriter.Field(emitter, "summary", rule.Summary);
        RuleFileWriter.Field(emitter, "rationale", rule.Rationale);
        RuleFileWriter.Key(emitter, "check");
        emitter.Emit(RuleFileWriter.BlockMapping());
        RuleFileWriter.Field(emitter, "engine", "ast-grep");
        RuleFileWriter.Field(emitter, "language", rule.Check.Language);
        RuleFileWriter.Key(emitter, "files");
        RuleFileWriter.FlowList(emitter, rule.Check.Files);
        RuleFileWriter.Key(emitter, "rule");
        RuleFileWriter.WriteJson(emitter, rule.Check.Rule);
        if (rule.Fix is { } fix)
        {
            RuleFileWriter.Field(emitter, "fix", fix);
        }

        emitter.Emit(new MappingEnd());
        RuleFileWriter.Field(emitter, "message", rule.Message);
        RuleFileWriter.Key(emitter, "tests");
        emitter.Emit(RuleFileWriter.BlockMapping());
        RuleTestFileWriter.Cases(emitter, "valid", rule.Valid);
        RuleTestFileWriter.Cases(emitter, "invalid", rule.Invalid);
        emitter.Emit(new MappingEnd());
        emitter.Emit(new MappingEnd());
    }
}
