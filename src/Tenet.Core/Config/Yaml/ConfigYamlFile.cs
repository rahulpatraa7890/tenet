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
    /// <summary>
    /// Reads the file, bounded and only when it can seek (see <see cref="ReadBounded"/>). A link is followed here;
    /// the repo config refuses links before it calls this (<see cref="RefuseLink"/>).
    /// </summary>
    public static Result<string> ReadText(string path, string label)
    {
        try
        {
            if (Directory.Exists(path))
            {
                return Result<string>.Failure(Invalid(label, "this is a folder, not a regular file."));
            }

            // A FIFO or device reports a length of 0, and opening one for reading can wait for a writer (owner decision Q7,
            // 2026-12-08): a file that reports no content is not opened; its text is empty.
            if (ReportsNoContent(path))
            {
                return Result<string>.Success(string.Empty);
            }

            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            return ReadBounded(stream, label);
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
        catch (NotSupportedException)
        {
            return Unreadable(label);
        }
    }

    /// <summary>A failure when the file or folder is a symbolic link, junction or other reparse point; otherwise null.</summary>
    public static Error? RefuseLink(FileSystemInfo entry, string label)
    {
        try
        {
            return entry.LinkTarget is not null || (entry.Exists && entry.Attributes.HasFlag(FileAttributes.ReparsePoint))
                ? Invalid(label, $"'{entry.Name}' is a link. A repository is untrusted, so Tenet reads its config only from a regular file (FR-19).")
                : null;
        }
        catch (IOException)
        {
            return Invalid(label, "the file cannot be read.");
        }
        catch (UnauthorizedAccessException)
        {
            return Invalid(label, "the file cannot be read.");
        }
    }

    /// <summary>
    /// Reads at most <see cref="ConfigLimits.MaxFileBytes"/> bytes and refuses the file when there are more. The
    /// reported length is never trusted: a device reports 0 and a file can grow after it was measured.
    /// </summary>
    public static Result<string> ReadBounded(Stream stream, string label)
    {
        // A pipe or terminal cannot seek, and reading one could block a hook until the user types.
        if (!stream.CanSeek)
        {
            return Result<string>.Failure(Invalid(label, "this is not a regular file."));
        }

        var buffer = new byte[ConfigLimits.MaxFileBytes + 1];
        var total = 0;
        int read;
        while (total < buffer.Length && (read = stream.Read(buffer, total, buffer.Length - total)) > 0)
        {
            total += read;
        }

        if (total > ConfigLimits.MaxFileBytes)
        {
            return Result<string>.Failure(
                Invalid(label, $"the file is larger than {ConfigLimits.MaxFileBytes} bytes, which no config needs."));
        }

        using var reader = new StreamReader(new MemoryStream(buffer, 0, total), System.Text.Encoding.UTF8);
        return Result<string>.Success(reader.ReadToEnd());
    }

    /// <summary>
    /// Parses the text into a tree with exactly one document whose root is a mapping. Deep nesting, anchors and
    /// aliases are refused first: building the tree recurses once per level, and deep input would overflow the stack,
    /// which kills the process and cannot be caught; a few aliases of aliases can keep it busy without end (SPEC.md
    /// §5.2, DECISIONS YAML-1).
    /// </summary>
    public static Result<YamlMappingNode> ParseRoot(string text, string label)
    {
        if (CheckEvents(text, label) is { } refused)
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

    // One flat pass over the parser events (no recursion), stopping at the first anchor, alias or level past the limit.
    private static Error? CheckEvents(string text, string label)
    {
        var parser = new Parser(new StringReader(text));
        var depth = 0;
        try
        {
            while (parser.MoveNext())
            {
                if (parser.Current is AnchorAlias)
                {
                    return InvalidAt(label, parser.Current.Start, "an alias is not allowed in a config file.");
                }

                if (parser.Current is NodeEvent { Anchor.IsEmpty: false })
                {
                    return InvalidAt(label, parser.Current.Start, "an anchor is not allowed in a config file.");
                }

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

    // The length is the one of the file a link points to: on Windows a link reports its own length, which is 0. A target
    // that does not exist is left to the open, which reports it missing.
    private static bool ReportsNoContent(string path)
    {
        var file = new FileInfo(path);
        var measured = file.LinkTarget is null ? file : file.ResolveLinkTarget(returnFinalTarget: true);
        return measured is FileInfo { Exists: true, Length: 0 };
    }

    private static Result<string> Missing(string label) =>
        Result<string>.Failure(new Error(ErrorCode.FileNotFound, $"{label} does not exist."));

    private static Result<string> Unreadable(string label) => Result<string>.Failure(Invalid(label, "the file cannot be read."));

    private static Error InvalidAt(string label, Mark mark, string problem) =>
        Invalid(label, $"line {mark.Line}, column {mark.Column}: {problem}");
}
