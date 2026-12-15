using Tenet.Core.Results;

namespace Tenet.Core.Checks;

/// <summary>
/// Writes and reads rule pack files (SPEC.md §5.8, §7.20; FR-25; Repository, R-PAT-4). A pack is untrusted data (FR-19):
/// it is read with a 1 MiB cap, never through a link, as data only. A path is the full path the developer named.
/// </summary>
public interface IRulePackStore
{
    /// <summary>
    /// The pack at <paramref name="path"/>: its name and one entry per rule, each the rule or the problem that refuses it.
    /// Fails, reading nothing more, with FileNotFound, PathIsLink or ConfigInvalid when the pack cannot be read at all.
    /// </summary>
    Task<Result<RulePackContents>> ReadAsync(string path, CancellationToken cancellationToken);

    /// <summary>
    /// Writes <paramref name="pack"/> to <paramref name="path"/> as a whole-file write (SPEC.md §5.7). Refused, writing
    /// nothing, when the text would be over 1 MiB or would not read back as this pack, when the folder does not exist, or
    /// when the path is a link.
    /// </summary>
    Task<Result> WriteAsync(string path, RulePack pack, CancellationToken cancellationToken);
}
