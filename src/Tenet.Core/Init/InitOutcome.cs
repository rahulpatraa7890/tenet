namespace Tenet.Core.Init;

/// <summary>What one part of <c>tenet init</c> did (SPEC.md §7.11).</summary>
public enum InitOutcome
{
    /// <summary>Tenet created or changed a file.</summary>
    Changed,

    /// <summary>The file already had what Tenet adds; nothing was written (a second run changes nothing).</summary>
    Unchanged,

    /// <summary>Information for the developer: a step to take by hand, or a part that was skipped on purpose.</summary>
    Note,

    /// <summary>Tenet would not write this part (a link, a file it cannot edit safely, a folder outside the repository).</summary>
    Refused,

    /// <summary>The repo config is invalid, so <c>init</c> stopped before writing anything else.</summary>
    ConfigError,
}
