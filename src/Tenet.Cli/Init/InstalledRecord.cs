using Tenet.Core.Init;
using YamlDotNet.Core;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace Tenet.Cli.Init;

/// <summary>
/// Keeps <c>.tenet/installed.yml</c> (SPEC.md §7.11, owner decision T1.15-j): yes/no flags for the fixed list of things
/// <c>init</c> created, so <c>tenet uninstall</c> can tell what it may delete. A flag once set is never cleared. The file
/// sits in a repository folder, so it is read as untrusted data: bounded, depth-checked, unknown keys refused; a file
/// Tenet cannot read is reported and left as it is.
/// </summary>
internal sealed class InstalledRecord(GuardedFiles files)
{
    private const string Label = ".tenet/installed.yml";
    private const int SupportedVersion = 1;
    private const int MaxLength = 64 * 1024;

    /// <summary>Adds <paramref name="created"/> to the record in <paramref name="repositoryRoot"/>, keeping every flag already set.</summary>
    public InitMessage Update(string repositoryRoot, IReadOnlyCollection<InstalledItem> created)
    {
        var path = Path.Combine(repositoryRoot, ".tenet", "installed.yml");
        var read = files.ReadText(repositoryRoot, path);
        if (!read.IsSuccess)
        {
            return new InitMessage(InitOutcome.Refused, read.Error.Message);
        }

        var document = read.Value is { } text ? Parse(text) : new InstalledDocument { Version = SupportedVersion };
        if (document is null)
        {
            return new InitMessage(
                InitOutcome.Refused,
                $"{Label} was not changed: it is not a record Tenet wrote (version {SupportedVersion}, yes/no flags only). "
                + "Delete it and run `tenet init` again; `tenet uninstall` then deletes only what this run creates.");
        }

        foreach (var item in created)
        {
            Set(document, item);
        }

        var updated = Serializer().Serialize(document).Replace("\r\n", "\n", StringComparison.Ordinal);
        if (updated == read.Value)
        {
            return new InitMessage(InitOutcome.Unchanged, $"{Label} is up to date.");
        }

        var written = files.WriteText(repositoryRoot, path, updated, executable: false);
        return written.IsSuccess
            ? new InitMessage(InitOutcome.Changed, $"Recorded in {Label} what init created.")
            : new InitMessage(InitOutcome.Refused, written.Error.Message);
    }

    // Null when the text is not a version-1 record of known yes/no flags.
    private static InstalledDocument? Parse(string text)
    {
        if (text.Length > MaxLength || YamlOutline.Parse(text, Label) is not { IsSuccess: true, Value: YamlOutlineMapping })
        {
            return null;
        }

        try
        {
            var document = new StaticDeserializerBuilder(new InstalledYamlContext())
                .WithNamingConvention(UnderscoredNamingConvention.Instance)
                .Build()
                .Deserialize<InstalledDocument>(text);
            return document.Version == SupportedVersion ? document : null;
        }
        catch (YamlException)
        {
            return null;
        }
    }

    private static ISerializer Serializer() =>
        new StaticSerializerBuilder(new InstalledYamlContext())
            .WithNamingConvention(UnderscoredNamingConvention.Instance)
            .ConfigureDefaultValuesHandling(DefaultValuesHandling.Preserve)
            .Build();

    // The one place an item is mapped to its flag.
    private static void Set(InstalledDocument document, InstalledItem item)
    {
        switch (item)
        {
            case InstalledItem.ClaudeSettingsFile:
                document.ClaudeSettingsFile = true;
                break;
            case InstalledItem.ClaudeFolder:
                document.ClaudeFolder = true;
                break;
            case InstalledItem.GitPreCommit:
                document.GitPreCommit = true;
                break;
            case InstalledItem.GitPostCommit:
                document.GitPostCommit = true;
                break;
            case InstalledItem.HuskyPreCommit:
                document.HuskyPreCommit = true;
                break;
            case InstalledItem.HuskyPostCommit:
                document.HuskyPostCommit = true;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(item), item, "Unknown installed item.");
        }
    }
}
