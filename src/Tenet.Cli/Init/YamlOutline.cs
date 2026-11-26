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
            if (root.Problem is { } problem)
            {
                return Invalid(label, problem);
            }

            // Lines added at the end of the file would land after an explicit `...` and outside the document.
            if (!parser.Consume<DocumentEnd>().IsImplicit)
            {
                return Invalid(label, "it ends with a YAML document end marker (...)");
            }

            return parser.TryConsume<StreamEnd>(out _)
                ? Result<YamlOutlineNode?>.Success(root.Node)
                : Invalid(label, "it holds more than one YAML document");
        }
        catch (YamlException exception)
        {
            return Invalid(label, $"it is not valid YAML (line {exception.Start.Line})");
        }
    }

    // A node, or the reason the file has a shape Tenet does not edit.
    private static (YamlOutlineNode? Node, string? Problem) ReadNode(IParser parser, int depth)
    {
        if (depth > MaxDepth)
        {
            return (null, $"it is nested more than {MaxDepth} levels deep");
        }

        if (parser.TryConsume<Scalar>(out var scalar))
        {
            return (new YamlOutlineScalar((int)scalar.Start.Index, (int)scalar.End.Index, scalar.Value), null);
        }

        if (parser.TryConsume<AnchorAlias>(out var alias))
        {
            return (new YamlOutlineScalar((int)alias.Start.Index, (int)alias.End.Index, "*" + alias.Value) { IsAlias = true }, null);
        }

        if (parser.TryConsume<MappingStart>(out var mappingStart))
        {
            var entries = new List<YamlOutlineEntry>();
            var keys = new HashSet<string>(StringComparer.Ordinal);
            MappingEnd mappingEnd;
            while (!parser.TryConsume<MappingEnd>(out mappingEnd!))
            {
                var key = ReadNode(parser, depth + 1);
                if (key.Problem is not null)
                {
                    return key;
                }

                if (key.Node is not YamlOutlineScalar { IsAlias: false } keyScalar)
                {
                    return (null, "it has a key that is not plain text");
                }

                // Tools disagree on which of two equal keys wins, so Tenet could add to the one that is ignored.
                if (!keys.Add(keyScalar.Value))
                {
                    var shown = keyScalar.Value.Length <= 64 && !keyScalar.Value.Any(char.IsControl) ? $"'{keyScalar.Value}'" : "(a long or multi-line key)";
                    return (null, $"the key {shown} appears more than once in one mapping");
                }

                var value = ReadNode(parser, depth + 1);
                if (value.Problem is not null)
                {
                    return value;
                }

                entries.Add(new YamlOutlineEntry(keyScalar, value.Node!));
            }

            return (new YamlOutlineMapping(
                (int)mappingStart.Start.Index, (int)mappingEnd.End.Index, mappingStart.Style != MappingStyle.Flow, entries)
            {
                HasAnchor = !mappingStart.Anchor.IsEmpty,
            }, null);
        }

        var sequenceStart = parser.Consume<SequenceStart>();
        var items = new List<YamlOutlineNode>();
        SequenceEnd sequenceEnd;
        while (!parser.TryConsume<SequenceEnd>(out sequenceEnd!))
        {
            var item = ReadNode(parser, depth + 1);
            if (item.Problem is not null)
            {
                return item;
            }

            items.Add(item.Node!);
        }

        return (new YamlOutlineSequence(
            (int)sequenceStart.Start.Index, (int)sequenceEnd.End.Index, sequenceStart.Style != SequenceStyle.Flow, items)
        {
            HasAnchor = !sequenceStart.Anchor.IsEmpty,
        }, null);
    }

    private static Result<YamlOutlineNode?> Invalid(string label, string reason) =>
        Result<YamlOutlineNode?>.Failure(new Error(ErrorCode.FileNotEditable, $"{label} was not changed: {reason}."));
}
