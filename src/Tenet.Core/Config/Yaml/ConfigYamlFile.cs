using Tenet.Core.Results;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.RepresentationModel;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace Tenet.Core.Config.Yaml;

/// <summary>
/// Reads one config file: its text, its YAML tree and its typed document. Every failure is a <see cref="Result{T}"/>
/// whose message names the file and a position, never a value, which could be a secret (R-ERR-5).
/// </summary>
internal static class ConfigYamlFile
{
    /// <summary>Reads the file, refusing one larger than <see cref="ConfigLimits.MaxFileBytes"/> before reading it.</summary>
    public static Result<string> ReadText(string path, string label)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (stream.Length > ConfigLimits.MaxFileBytes)
            {
                return Result<string>.Failure(
                    Invalid(label, $"the file is larger than {ConfigLimits.MaxFileBytes} bytes, which no config needs."));
            }

            using var reader = new StreamReader(stream);
            return Result<string>.Success(reader.ReadToEnd());
        }
        catch (FileNotFoundException)
        {
            return Missing(label);
        }
        catch (DirectoryNotFoundException)
        {
            return Missing(label);
        }
        catch (IOException)
        {
            return Unreadable(label);
        }
        catch (UnauthorizedAccessException)
        {
            return Unreadable(label);
        }
    }

    /// <summary>
    /// Parses the text into a tree with exactly one document whose root is a mapping. The nesting depth is checked
    /// first, because building the tree recurses once per level and deep input would overflow the stack, which
    /// kills the process and cannot be caught.
    /// </summary>
    public static Result<YamlMappingNode> ParseRoot(string text, string label)
    {
        if (CheckDepth(text, label) is { } tooDeep)
        {
            return Result<YamlMappingNode>.Failure(tooDeep);
        }

        var stream = new YamlStream();
        try
        {
            stream.Load(new StringReader(text));
        }
        catch (YamlException exception)
        {
            return Result<YamlMappingNode>.Failure(InvalidAt(label, exception.Start, "the file is not valid YAML."));
        }

        if (stream.Documents.Count != 1 || stream.Documents[0].RootNode is not YamlMappingNode root)
        {
            return Result<YamlMappingNode>.Failure(
                Invalid(label, "the file must hold exactly one YAML document, a mapping that starts with 'version: 1'."));
        }

        return Result<YamlMappingNode>.Success(root);
    }

    /// <summary>Reads the text into a typed document; an unknown key or a wrong value type fails.</summary>
    public static Result<T> Deserialize<T>(string text, string label)
    {
        var deserializer = new StaticDeserializerBuilder(new ConfigYamlContext())
            .WithNamingConvention(UnderscoredNamingConvention.Instance)
            .Build();
        try
        {
            return Result<T>.Success(deserializer.Deserialize<T>(text));
        }
        catch (YamlException exception)
        {
            return Result<T>.Failure(InvalidAt(label, exception.Start, "unknown key, or a value of the wrong type."));
        }
    }

    public static Error Invalid(string label, string problem) => new(ErrorCode.ConfigInvalid, $"{label}: {problem}");

    // One flat pass over the parser events (no recursion), stopping at the first level past the limit.
    private static Error? CheckDepth(string text, string label)
    {
        var parser = new Parser(new StringReader(text));
        var depth = 0;
        try
        {
            while (parser.MoveNext())
            {
                if (parser.Current is MappingStart or SequenceStart)
                {
                    depth++;
                    if (depth > ConfigLimits.MaxNestingDepth)
                    {
                        return InvalidAt(
                            label, parser.Current.Start, $"the file is nested more than {ConfigLimits.MaxNestingDepth} levels deep.");
                    }
                }
                else if (parser.Current is MappingEnd or SequenceEnd)
                {
                    depth--;
                }
            }
        }
        catch (YamlException exception)
        {
            return InvalidAt(label, exception.Start, "the file is not valid YAML.");
        }

        return null;
    }

    private static Result<string> Missing(string label) =>
        Result<string>.Failure(new Error(ErrorCode.FileNotFound, $"{label} does not exist."));

    private static Result<string> Unreadable(string label) => Result<string>.Failure(Invalid(label, "the file cannot be read."));

    private static Error InvalidAt(string label, Mark mark, string problem) =>
        Invalid(label, $"line {mark.Line}, column {mark.Column}: {problem}");
}
