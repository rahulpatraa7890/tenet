using System.Collections.Frozen;
using System.Globalization;
using Tenet.Checks.RuleTests;
using Tenet.Core.Domain;
using Tenet.Core.Generation;
using Tenet.Core.Results;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.RepresentationModel;

namespace Tenet.Checks.RuleFiles;

/// <summary>
/// The YAML a developer edits before confirming the examples of a rule stated in words (SPEC.md §7.17 step 3; DECISIONS
/// P3-11 a): exactly <c>language</c>, <c>files</c>, <c>invalid</c> and <c>valid</c>, all required. It is read with the
/// YAML rules of a rule file (one mapping, no anchor, alias or tag, bounded nesting), so the edit can only hold data. A
/// problem is ExampleInvalid and names a position, never a value (R-ERR-5). An example is written so that it reads back
/// as exactly the same text, as a rule test case is (§5.4).
/// </summary>
public sealed class WordsExamplesDocument : IWordsExamplesDocument
{
    private const string Header =
        "# tenet learn --rule: the examples of the rule. Edit language, files, the invalid examples (code that breaks the\n"
        + "# rule) and the valid ones (code that follows it), then save and close the editor.\n";

    private const string NotOneMapping =
        "the edited examples must be exactly one YAML document, a mapping of language, files, invalid and valid.";

    private static readonly FrozenSet<string> Keys =
        new[] { "language", "files", "invalid", "valid" }.ToFrozenSet(StringComparer.Ordinal);

    /// <inheritdoc />
    public string Write(WordsExamples examples)
    {
        ArgumentNullException.ThrowIfNull(examples);
        using var text = new StringWriter(CultureInfo.InvariantCulture) { NewLine = "\n" };
        var emitter = new Emitter(text, EmitterSettings.Default.WithNewLine("\n"));
        emitter.Emit(new StreamStart());
        emitter.Emit(new DocumentStart(null, null, isImplicit: true));
        emitter.Emit(RuleFileWriter.BlockMapping());
        RuleFileWriter.Field(emitter, "language", examples.Language);
        RuleFileWriter.Key(emitter, "files");
        RuleFileWriter.FlowList(emitter, [.. examples.Files.Select(glob => glob.Value)]);
        RuleTestFileWriter.Cases(emitter, "invalid", Of(examples, CandidateExampleKind.Invalid));
        RuleTestFileWriter.Cases(emitter, "valid", Of(examples, CandidateExampleKind.Valid));
        emitter.Emit(new MappingEnd());
        emitter.Emit(new DocumentEnd(isImplicit: true));
        emitter.Emit(new StreamEnd());
        return Header + text;
    }

    /// <inheritdoc />
    public Result<WordsExamplesEdit> Read(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var label = RuleFileLabel.ForExamples();

        // An editor may save with a byte order mark, as for rule files (DECISIONS P3-1 p).
        var document = RuleYamlDocument.Load(text.StartsWith('\uFEFF') ? text[1..] : text, label, RuleFileLimits.MaxNestingDepth, NotOneMapping);
        if (!document.IsSuccess)
        {
            return Result<WordsExamplesEdit>.Failure(document.Error);
        }

        var root = document.Value;
        var reader = new RuleFieldReader(label);
        var fields = reader.Fields(root, "the edited examples", Keys);
        var language = reader.Text(reader.Required(fields, root, "language"), "language", Unchecked);
        var files = reader.List(reader.Required(fields, root, "files"), "files", 1, RuleFileLimits.MaxGlobs)
            .Select(glob => reader.Text(glob, "files", Unchecked))
            .ToList();
        var invalid = Codes(reader, reader.Required(fields, root, "invalid"), "invalid");
        var valid = Codes(reader, reader.Required(fields, root, "valid"), "valid");
        return reader.Error is { } error
            ? Result<WordsExamplesEdit>.Failure(error)
            : Result<WordsExamplesEdit>.Success(new WordsExamplesEdit(language, files, invalid, valid));
    }

    private static List<string> Of(WordsExamples examples, CandidateExampleKind kind) =>
        [.. examples.Examples.Where(example => example.Kind == kind).Select(example => example.Code.Value)];

    // Any number of examples: the run refuses a confirmation without one of each kind (DECISIONS P3-11 p, t).
    private static List<string> Codes(RuleFieldReader reader, YamlNode? node, string name) =>
        [.. reader.List(node, name, 0, int.MaxValue).Select(item => reader.Prose(item, name, Unchecked))];

    // The limits of SPEC.md §7.17 and §5.3 are checked later, on the redacted values.
    private static string? Unchecked(string text) => null;
}
