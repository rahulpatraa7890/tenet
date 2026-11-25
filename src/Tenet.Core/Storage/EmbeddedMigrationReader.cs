using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;

namespace Tenet.Core.Storage;

/// <summary>Reads the migration scripts embedded in an assembly as <c>&lt;prefix&gt;NNN_name.sql</c> (SPEC.md §5.7).</summary>
public sealed partial class EmbeddedMigrationReader
{
    private readonly Assembly assembly;
    private readonly string resourcePrefix;

    /// <summary>Creates a reader for the resources of <paramref name="assembly"/> whose names start with <paramref name="resourcePrefix"/>.</summary>
    public EmbeddedMigrationReader(Assembly assembly, string resourcePrefix)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        ArgumentException.ThrowIfNullOrWhiteSpace(resourcePrefix);

        this.assembly = assembly;
        this.resourcePrefix = resourcePrefix;
    }

    /// <summary>Returns every script under the prefix, ordered by number. A badly named script is a packaging bug and throws.</summary>
    public IReadOnlyList<Migration> Read() =>
        [.. assembly.GetManifestResourceNames()
            .Where(name => name.StartsWith(resourcePrefix, StringComparison.Ordinal))
            .Select(ReadOne)
            .OrderBy(migration => migration.Version)];

    [GeneratedRegex(@"^(?<version>[0-9]{3})_(?<name>[A-Za-z0-9_]+)\.sql$", RegexOptions.CultureInvariant)]
    private static partial Regex ScriptName();

    private Migration ReadOne(string resourceName)
    {
        var fileName = resourceName[resourcePrefix.Length..];
        var match = ScriptName().Match(fileName);
        if (!match.Success)
        {
            throw new InvalidOperationException(
                $"Embedded migration '{resourceName}' is not named NNN_name.sql (three digits).");
        }

        using var stream = assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"Embedded migration '{resourceName}' cannot be opened.");
        using var reader = new StreamReader(stream);

        return new Migration(
            int.Parse(match.Groups["version"].Value, NumberStyles.None, CultureInfo.InvariantCulture),
            match.Groups["name"].Value,
            reader.ReadToEnd());
    }
}
