using Tenet.Core.Results;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.RepresentationModel;

namespace Tenet.Checks.RuleFiles;

/// <summary>
/// Turns the text of a rule file into one YAML tree, data only (SPEC.md §5.3; DECISIONS P3-1 b, o). A first flat pass
/// over the parser events refuses deep nesting (building the tree recurses once per level, and a stack overflow cannot
/// be caught), anchors and aliases (an alias can multiply a small file into a huge tree) and explicit tags. Only then is
/// the tree built: exactly one document whose root is a mapping, with no duplicate key.
/// </summary>
internal static class RuleYamlDocument
{
    private const string NotOneMapping = "the file must hold exactly one YAML document, a mapping that starts with 'id:'.";

    public static Result<YamlMappingNode> Load(string text, RuleFileLabel label) =>
        Load(text, label, RuleFileLimits.MaxNestingDepth, NotOneMapping);

    /// <summary>
    /// The YAML tree of <paramref name="text"/>, nested at most <paramref name="maxDepth"/> levels;
    /// <paramref name="notOneMapping"/> is the problem when it is not exactly one document whose root is a mapping.
    /// </summary>
    public static Result<YamlMappingNode> Load(string text, RuleFileLabel label, int maxDepth, string notOneMapping)
    {
        if (CheckEvents(text, label, maxDepth) is { } refused)
        {
            return Result<YamlMappingNode>.Failure(refused);
        }

        var stream = new YamlStream();
        try
        {
            stream.Load(new StringReader(text));
        }
        catch (YamlException exception)
        {
            return Result<YamlMappingNode>.Failure(label.InvalidAt(exception.Start, $"{label.Subject} is not valid YAML, or a key appears twice."));
        }
        catch (ArgumentException)
        {
            return Result<YamlMappingNode>.Failure(label.Invalid("a key appears twice in one mapping."));
        }

        return stream.Documents.Count == 1 && stream.Documents[0].RootNode is YamlMappingNode root
            ? Result<YamlMappingNode>.Success(root)
            : Result<YamlMappingNode>.Failure(label.Invalid(notOneMapping));
    }

    private static Error? CheckEvents(string text, RuleFileLabel label, int maxDepth)
    {
        var parser = new Parser(new StringReader(text));
        var depth = 0;
        try
        {
            while (parser.MoveNext())
            {
                var current = parser.Current!;
                if (current is AnchorAlias)
                {
                    return label.InvalidAt(current.Start, $"an alias is not allowed in {label.Document}.");
                }

                if (current is NodeEvent node && (!node.Anchor.IsEmpty || !node.Tag.IsEmpty))
                {
                    return label.InvalidAt(current.Start, $"an anchor or an explicit tag is not allowed in {label.Document}.");
                }

                if (current is MappingStart or SequenceStart && ++depth > maxDepth)
                {
                    return label.InvalidAt(current.Start, $"{label.Subject} is nested more than {maxDepth} levels deep.");
                }

                if (current is MappingEnd or SequenceEnd)
                {
                    depth--;
                }
            }
        }
        catch (YamlException exception)
        {
            return label.InvalidAt(exception.Start, $"{label.Subject} is not valid YAML.");
        }

        return null;
    }
}
