namespace Tenet.Cli.Init;

/// <summary>
/// The steps of <see cref="GuardedFiles.WriteText"/> before a file is replaced (SPEC.md §5.7, R-SEC-17). Tests make a
/// step fail to show that the old file survives it byte for byte.
/// </summary>
internal enum WriteStep
{
    /// <summary>The temporary file is created beside the target.</summary>
    CreateTemporary,

    /// <summary>The new text is written to the temporary file.</summary>
    Write,

    /// <summary>The temporary file is flushed to disk.</summary>
    Flush,

    /// <summary>The temporary file gets the old file's Unix mode (or the executable mode for a new script).</summary>
    SetMode,

    /// <summary>The temporary file is moved over the target.</summary>
    Move,
}
