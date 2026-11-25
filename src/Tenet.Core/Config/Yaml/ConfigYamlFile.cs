using Tenet.Core.Results;
using YamlDotNet.Core;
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
    public static Result<string> ReadText(string path, string label)
    {
        try
        {
            return Result<string>.Success(File.ReadAllText(path));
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

    /// <summary>Parses the text into a tree with exactly one document whose root is a mapping.</summary>
    public static Result<YamlMappingNode> ParseRoot(string text, string label)
    {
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

    private static Result<string> Missing(string label) =>
        Result<string>.Failure(new Error(ErrorCode.FileNotFound, $"{label} does not exist."));

    private static Result<string> Unreadable(string label) => Result<string>.Failure(Invalid(label, "the file cannot be read."));

    private static Error InvalidAt(string label, Mark mark, string problem) =>
        Invalid(label, $"line {mark.Line}, column {mark.Column}: {problem}");
}
