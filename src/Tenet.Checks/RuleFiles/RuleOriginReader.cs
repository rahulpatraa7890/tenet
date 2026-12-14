using System.Collections.Frozen;
using System.Text.RegularExpressions;
using Tenet.Core.Checks;
using Tenet.Core.Storage;
using YamlDotNet.RepresentationModel;

namespace Tenet.Checks.RuleFiles;

/// <summary>
/// Reads the <c>learned_from</c> list (SPEC.md §5.3; DECISIONS P3-1 h): each entry is exactly one of the four kinds,
/// with exactly its own fields. One entry per kind in a table, so a new kind is a new row, not a new branch.
/// </summary>
internal static partial class RuleOriginReader
{
    private const string Kind = "kind";

    private static readonly FrozenDictionary<string, (FrozenSet<string> Keys, Func<RuleFieldReader, IReadOnlyDictionary<string, YamlNode>, YamlNode, RuleOrigin> Read)> Kinds =
        new Dictionary<string, (FrozenSet<string>, Func<RuleFieldReader, IReadOnlyDictionary<string, YamlNode>, YamlNode, RuleOrigin>)>(StringComparer.Ordinal)
        {
            [SilentGitOrigin.KindText] = (Keys("commits"), (reader, fields, entry) => new SilentGitOrigin(
                [.. reader.List(reader.Required(fields, entry, "commits"), "commits", 1, RuleFileLimits.MaxCommits)
                    .Select(commit => reader.Text(commit, "commits", CheckCommit))])),
            [ChatOrigin.KindText] = (Keys("session"), (reader, fields, entry) => new ChatOrigin(
                reader.Text(reader.Required(fields, entry, "session"), "session", CheckSession))),
            [WordsOrigin.KindText] = (Keys("by"), (reader, fields, entry) => new WordsOrigin(
                reader.Prose(reader.Required(fields, entry, "by"), "by", RuleTextRules.OneLine(RuleFileLimits.MaxName)))),
            [ImportedOrigin.KindText] = (Keys("pack", "source_rule"), (reader, fields, entry) => new ImportedOrigin(
                reader.Text(reader.Required(fields, entry, "pack"), "pack", CheckSlug),
                reader.Text(reader.Required(fields, entry, "source_rule"), "source_rule", CheckSlug))),
        }.ToFrozenDictionary(StringComparer.Ordinal);

    public static IReadOnlyList<RuleOrigin> Read(RuleFieldReader reader, YamlNode? node)
    {
        var origins = new List<RuleOrigin>();
        foreach (var entry in reader.List(node, "learned_from", 1, RuleFileLimits.MaxOrigins))
        {
            // The kind is read first, with every key allowed, to know which keys this entry may hold.
            var kindNode = (entry as YamlMappingNode)?.Children
                .FirstOrDefault(pair => pair.Key is YamlScalarNode { Value: Kind }).Value;
            var kindText = kindNode is null ? null : reader.Scalar(kindNode, Kind);
            if (kindText is null || !Kinds.TryGetValue(kindText, out var kind))
            {
                reader.Fail(entry.Start, "each 'learned_from' entry needs a 'kind' of silent_git, chat, words or imported.");
                return origins;
            }

            var fields = reader.Fields(entry, "learned_from", kind.Keys);
            origins.Add(kind.Read(reader, fields, entry));
        }

        return origins;
    }

    private static FrozenSet<string> Keys(params string[] keys) => keys.Append(Kind).ToFrozenSet(StringComparer.Ordinal);

    private static string? CheckCommit(string commit) =>
        CommitPattern().IsMatch(commit) ? null : "must be commit ids of 7 to 64 lowercase hex digits.";

    private static string? CheckSession(string session) =>
        KeyFormat.CheckSessionId(session) is null ? null : "must be a session id: 8 to 64 lowercase hex digits and dashes.";

    private static string? CheckSlug(string slug) =>
        RuleId.IsValid(slug) ? null : $"must be a slug of at most {RuleId.MaxLength} characters (lowercase letters, digits, single dashes; not only digits).";

    [GeneratedRegex(@"\A[0-9a-f]{7,64}\z", RegexOptions.CultureInvariant)]
    private static partial Regex CommitPattern();
}
