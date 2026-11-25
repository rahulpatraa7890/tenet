using Tenet.Core.Results;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;

namespace Tenet.Cli.Init;

/// <summary>
/// The shape of a YAML hook config with the character position of every node, so Tenet can add lines to the text
/// without rewriting it: comments, quoting and order stay exactly as they were. Read with YamlDotNet's parser, which
/// runs nothing; the depth is limited, because the file comes from the repository.
/// </summary>
internal static class YamlOutline
{
    private const int MaxDepth = 64;

    /// <summary>The root node of the single document in <paramref name="text"/>, or null when the file has no content.</summary>
    public static Result<YamlOutlineNode?> Parse(string text, string label)
    {
        try
        {
            var parser = new Parser(new StringReader(text));
            parser.Consume<StreamStart>();
            if (parser.TryConsume<StreamEnd>(out _))
            {
                return Result<YamlOutlineNode?>.Success(null);
            }

            parser.Consume<DocumentStart>();
            var root = ReadNode(parser, 0);
            parser.Consume<DocumentEnd>();
            return parser.TryConsume<StreamEnd>(out _)
                ? root is null ? Invalid(label, "it has a node Tenet does not read") : Result<YamlOutlineNode?>.Success(root)
                : Invalid(label, "it holds more than one YAML document");
        }
        catch (YamlException exception)
        {
            return Invalid(label, $"it is not valid YAML (line {exception.Start.Line})");
        }
    }

    // Null for a shape Tenet does not edit: a key that is not plain text, or nesting past the limit.
    private static YamlOutlineNode? ReadNode(IParser parser, int depth)
    {
        if (depth > MaxDepth)
        {
            return null;
        }

        if (parser.TryConsume<Scalar>(out var scalar))
        {
            return new YamlOutlineScalar((int)scalar.Start.Index, (int)scalar.End.Index, scalar.Value);
        }

        if (parser.TryConsume<AnchorAlias>(out var alias))
        {
            return new YamlOutlineScalar((int)alias.Start.Index, (int)alias.End.Index, "*");
        }

        if (parser.TryConsume<MappingStart>(out var mappingStart))
        {
            var entries = new List<YamlOutlineEntry>();
            MappingEnd mappingEnd;
            while (!parser.TryConsume<MappingEnd>(out mappingEnd!))
            {
                if (ReadNode(parser, depth + 1) is not YamlOutlineScalar key || ReadNode(parser, depth + 1) is not { } value)
                {
                    return null;
                }

                entries.Add(new YamlOutlineEntry(key, value));
            }

            return new YamlOutlineMapping(
                (int)mappingStart.Start.Index, (int)mappingEnd.End.Index, mappingStart.Style != MappingStyle.Flow, entries);
        }

        var sequenceStart = parser.Consume<SequenceStart>();
        var items = new List<YamlOutlineNode>();
        SequenceEnd sequenceEnd;
        while (!parser.TryConsume<SequenceEnd>(out sequenceEnd!))
        {
            if (ReadNode(parser, depth + 1) is not { } item)
            {
                return null;
            }

            items.Add(item);
        }

        return new YamlOutlineSequence(
            (int)sequenceStart.Start.Index, (int)sequenceEnd.End.Index, sequenceStart.Style != SequenceStyle.Flow, items);
    }

    private static Result<YamlOutlineNode?> Invalid(string label, string reason) =>
        Result<YamlOutlineNode?>.Failure(new Error(ErrorCode.FileNotEditable, $"{label} was not changed: {reason}."));
}
