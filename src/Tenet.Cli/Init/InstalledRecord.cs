using Tenet.Core.Init;
using Tenet.Core.Results;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace Tenet.Cli.Init;

/// <summary>
/// Keeps <c>.tenet/installed.yml</c> (SPEC.md §7.11, owner decision T1.15-j): yes/no flags for the fixed list of things
/// <c>init</c> created, so <c>tenet uninstall</c> can tell what it may delete. Init sets flags and never clears one;
/// uninstall clears the flag of each item it removes (SPEC.md §7.15). The file sits in a repository folder, so it is
/// read as untrusted data: bounded, depth-checked, anchors, aliases and unknown keys refused; a file Tenet cannot read
/// is reported and left as it is.
/// </summary>
internal sealed class InstalledRecord(GuardedFiles files)
{
    /// <summary>Where the record is, relative to the repository root, with <c>/</c> separators.</summary>
    public const string Label = ".tenet/installed.yml";

    private const int SupportedVersion = 1;
    // SPEC.md §7.11 (owner decision 2026-12-08): 64 KiB in bytes, enforced while reading (R-SEC-16).
    private const int MaxBytes = 64 * 1024;
    private static readonly string NotARecord = $"is not a record Tenet wrote (version {SupportedVersion}, yes/no flags only)";

    /// <summary>
    /// The items the record in <paramref name="repositoryRoot"/> lists: none when there is no record; a failure when it is
    /// a link or not a record Tenet wrote. Each flag only names an item; its path is fixed by the code that removes it.
    /// </summary>
    public Result<IReadOnlySet<InstalledItem>> Read(string repositoryRoot)
    {
        var read = files.ReadText(repositoryRoot, Path.Combine(repositoryRoot, ".tenet", "installed.yml"), MaxBytes);
        if (!read.IsSuccess)
        {
            return Result<IReadOnlySet<InstalledItem>>.Failure(read.Error);
        }

        if (read.Value is not { } text)
        {
            return Result<IReadOnlySet<InstalledItem>>.Success(new HashSet<InstalledItem>());
        }

        var (document, problem) = Parse(text);
        return document is not null
            ? Result<IReadOnlySet<InstalledItem>>.Success(Enum.GetValues<InstalledItem>().Where(item => IsSet(document, item)).ToHashSet())
            : Result<IReadOnlySet<InstalledItem>>.Failure(new Error(ErrorCode.FileNotEditable, $"{Label} {problem}."));
    }

    /// <summary>Adds <paramref name="created"/> to the record in <paramref name="repositoryRoot"/>, keeping every flag already set.</summary>
    public InitMessage Update(string repositoryRoot, IReadOnlyCollection<InstalledItem> created) =>
        Change(repositoryRoot, created, value: true, $"Recorded in {Label} what init created.");

    /// <summary>
    /// Clears the flags of <paramref name="removed"/> in the record in <paramref name="repositoryRoot"/>, keeping every
    /// other flag, so a later uninstall removes only what the latest init created (SPEC.md §7.15). No record, nothing to clear.
    /// </summary>
    public InitMessage Clear(string repositoryRoot, IReadOnlyCollection<InstalledItem> removed) =>
        Change(repositoryRoot, removed, value: false, $"Cleared in {Label} the flags of what uninstall removed or found already gone.");

    // Sets the flags of `items` to `value` and writes the record in one step (through a temporary file, never through a link).
    private InitMessage Change(string repositoryRoot, IReadOnlyCollection<InstalledItem> items, bool value, string changed)
    {
        var path = Path.Combine(repositoryRoot, ".tenet", "installed.yml");
        var read = files.ReadText(repositoryRoot, path, MaxBytes);
        if (!read.IsSuccess)
        {
            return new InitMessage(InitOutcome.Refused, read.Error.Message);
        }

        if (read.Value is null && !value)
        {
            return new InitMessage(InitOutcome.Unchanged, $"There is no {Label} to clear.");
        }

        var (document, problem) = read.Value is { } text ? Parse(text) : (new InstalledDocument { Version = SupportedVersion }, null);
        if (document is null)
        {
            return new InitMessage(
                InitOutcome.Refused,
                $"{Label} was not changed: it {problem}. "
                + "Delete it and run `tenet init` again; `tenet uninstall` then deletes only what this run creates.");
        }

        foreach (var item in items)
        {
            Set(document, item, value);
        }

        var updated = Serializer().Serialize(document).Replace("\r\n", "\n", StringComparison.Ordinal);
        if (updated == read.Value)
        {
            return new InitMessage(InitOutcome.Unchanged, $"{Label} is up to date.");
        }

        var written = files.WriteText(repositoryRoot, path, updated, executable: false);
        return written.IsSuccess
            ? new InitMessage(InitOutcome.Changed, changed)
            : new InitMessage(InitOutcome.Refused, written.Error.Message);
    }

    // The record, or what is wrong when the text is not a version-1 record of known yes/no flags.
    private static (InstalledDocument? Document, string? Problem) Parse(string text)
    {
        try
        {
            if (FindAnchorOrAlias(text) is { } found)
            {
                return (null, $"{NotARecord}: {found}");
            }

            if (YamlOutline.Parse(text, Label) is not { IsSuccess: true, Value: YamlOutlineMapping })
            {
                return (null, NotARecord);
            }

            var document = new StaticDeserializerBuilder(new InstalledYamlContext())
                .WithNamingConvention(UnderscoredNamingConvention.Instance)
                .Build()
                .Deserialize<InstalledDocument>(text);
            return document.Version == SupportedVersion ? (document, null) : (null, NotARecord);
        }
        catch (YamlException)
        {
            return (null, NotARecord);
        }
    }

    // One flat pass over the parser events, before anything is built from them: an alias to the root breaks the
    // deserializer (SPEC.md §7.11, DECISIONS YAML-1). The position is given, never the name.
    private static string? FindAnchorOrAlias(string text)
    {
        var parser = new Parser(new StringReader(text));
        while (parser.MoveNext())
        {
            var problem = parser.Current switch
            {
                AnchorAlias => "an alias is not allowed",
                NodeEvent { Anchor.IsEmpty: false } => "an anchor is not allowed",
                _ => null,
            };
            if (problem is not null)
            {
                return $"line {parser.Current!.Start.Line}, column {parser.Current.Start.Column}: {problem}";
            }
        }

        return null;
    }

    private static ISerializer Serializer() =>
        new StaticSerializerBuilder(new InstalledYamlContext())
            .WithNamingConvention(UnderscoredNamingConvention.Instance)
            .ConfigureDefaultValuesHandling(DefaultValuesHandling.Preserve)
            .Build();

    // Set and IsSet are the one place an item is mapped to its flag.
    private static void Set(InstalledDocument document, InstalledItem item, bool value)
    {
        switch (item)
        {
            case InstalledItem.ClaudeSettingsFile:
                document.ClaudeSettingsFile = value;
                break;
            case InstalledItem.ClaudeFolder:
                document.ClaudeFolder = value;
                break;
            case InstalledItem.GitPreCommit:
                document.GitPreCommit = value;
                break;
            case InstalledItem.GitPostCommit:
                document.GitPostCommit = value;
                break;
            case InstalledItem.HuskyPreCommit:
                document.HuskyPreCommit = value;
                break;
            case InstalledItem.HuskyPostCommit:
                document.HuskyPostCommit = value;
                break;
            case InstalledItem.ClaudeHooksObject:
                document.ClaudeHooksObject = value;
                break;
            case InstalledItem.ClaudeSessionStartList:
                document.ClaudeSessionStartList = value;
                break;
            case InstalledItem.ClaudePostModelSwitchList:
                document.ClaudePostModelSwitchList = value;
                break;
            case InstalledItem.ClaudePreToolUseList:
                document.ClaudePreToolUseList = value;
                break;
            case InstalledItem.ClaudePostToolUseList:
                document.ClaudePostToolUseList = value;
                break;
            case InstalledItem.ClaudeStopList:
                document.ClaudeStopList = value;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(item), item, "Unknown installed item.");
        }
    }

    // The reverse of Set: whether the record lists the item.
    private static bool IsSet(InstalledDocument document, InstalledItem item) => item switch
    {
        InstalledItem.ClaudeSettingsFile => document.ClaudeSettingsFile,
        InstalledItem.ClaudeFolder => document.ClaudeFolder,
        InstalledItem.GitPreCommit => document.GitPreCommit,
        InstalledItem.GitPostCommit => document.GitPostCommit,
        InstalledItem.HuskyPreCommit => document.HuskyPreCommit,
        InstalledItem.HuskyPostCommit => document.HuskyPostCommit,
        InstalledItem.ClaudeHooksObject => document.ClaudeHooksObject,
        InstalledItem.ClaudeSessionStartList => document.ClaudeSessionStartList,
        InstalledItem.ClaudePostModelSwitchList => document.ClaudePostModelSwitchList,
        InstalledItem.ClaudePreToolUseList => document.ClaudePreToolUseList,
        InstalledItem.ClaudePostToolUseList => document.ClaudePostToolUseList,
        InstalledItem.ClaudeStopList => document.ClaudeStopList,
        _ => throw new ArgumentOutOfRangeException(nameof(item), item, "Unknown installed item."),
    };
}
