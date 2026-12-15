using System.Globalization;
using Tenet.Checks.RuleFiles;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.RepresentationModel;

namespace Tenet.Checks.RuleTests;

/// <summary>
/// Writes a rule test file (SPEC.md §5.4): <c>id</c>, <c>valid</c> and <c>invalid</c>, in that order. A case is written
/// as a literal block when it has line breaks and reads back exactly that way, as a plain scalar when that reads back
/// exactly as the same string, and double-quoted otherwise (which escapes anything). Events are emitted directly, so no
/// reflection is used (R-AOT-2).
/// </summary>
internal static class RuleTestFileWriter
{
    public static string Write(string id, IReadOnlyList<string> valid, IReadOnlyList<string> invalid)
    {
        using var text = new StringWriter(CultureInfo.InvariantCulture) { NewLine = "\n" };
        var emitter = new Emitter(text, EmitterSettings.Default.WithNewLine("\n"));
        emitter.Emit(new StreamStart());
        emitter.Emit(new DocumentStart(null, null, isImplicit: true));
        emitter.Emit(new MappingStart(AnchorName.Empty, TagName.Empty, isImplicit: true, MappingStyle.Block));
        Plain(emitter, "id");
        Plain(emitter, id);
        Cases(emitter, "valid", valid);
        Cases(emitter, "invalid", invalid);
        emitter.Emit(new MappingEnd());
        emitter.Emit(new DocumentEnd(isImplicit: true));
        emitter.Emit(new StreamEnd());
        return text.ToString();
    }

    /// <summary>The list <paramref name="key"/> of test cases, each in a style that reads back as exactly that case (SPEC.md §5.4, §5.8).</summary>
    internal static void Cases(Emitter emitter, string key, IReadOnlyList<string> cases)
    {
        Plain(emitter, key);
        emitter.Emit(new SequenceStart(
            AnchorName.Empty, TagName.Empty, isImplicit: true, cases.Count == 0 ? SequenceStyle.Flow : SequenceStyle.Block));
        foreach (var code in cases)
        {
            emitter.Emit(Scalar(code, StyleFor(code)));
        }

        emitter.Emit(new SequenceEnd());
    }

    private static ScalarStyle StyleFor(string code) =>
        code.Contains('\n', StringComparison.Ordinal) && ReadsBack(code, ScalarStyle.Literal) ? ScalarStyle.Literal
        : YamlScalars.KindOfPlain(code) == YamlScalarKind.String && ReadsBack(code, ScalarStyle.Any) ? ScalarStyle.Any
        : ScalarStyle.DoubleQuoted;

    // Writes the case alone in the style and reads it back: the emitter may change the style, and a block or plain
    // scalar cannot hold every string (leading spaces, a carriage return, trailing blank lines).
    private static bool ReadsBack(string code, ScalarStyle style)
    {
        using var text = new StringWriter(CultureInfo.InvariantCulture) { NewLine = "\n" };
        var emitter = new Emitter(text, EmitterSettings.Default.WithNewLine("\n"));
        emitter.Emit(new StreamStart());
        emitter.Emit(new DocumentStart(null, null, isImplicit: true));
        emitter.Emit(new SequenceStart(AnchorName.Empty, TagName.Empty, isImplicit: true, SequenceStyle.Block));
        emitter.Emit(Scalar(code, style));
        emitter.Emit(new SequenceEnd());
        emitter.Emit(new DocumentEnd(isImplicit: true));
        emitter.Emit(new StreamEnd());

        var stream = new YamlStream();
        try
        {
            stream.Load(new StringReader(text.ToString()));
        }
        catch (YamlException)
        {
            return false;
        }

        return stream.Documents is [{ RootNode: YamlSequenceNode { Children: [YamlScalarNode scalar] } }]
            && scalar.Value == code
            && YamlScalars.KindOf(scalar) == YamlScalarKind.String;
    }

    private static Scalar Scalar(string value, ScalarStyle style) =>
        new(AnchorName.Empty, TagName.Empty, value, style, isPlainImplicit: true, isQuotedImplicit: true);

    private static void Plain(Emitter emitter, string value) =>
        emitter.Emit(new Scalar(AnchorName.Empty, TagName.Empty, value, ScalarStyle.Plain, isPlainImplicit: true, isQuotedImplicit: true));
}
