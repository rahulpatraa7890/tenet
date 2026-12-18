using Tenet.Core.Results;

namespace Tenet.Core.Repository;

/// <summary>
/// Reads and writes text files inside a base folder Tenet trusts (R-SEC-6, R-SEC-16, R-SEC-17; SPEC.md §5.7): a path
/// outside the base folder, or with a link anywhere below it, is refused; reads are bounded while reading and a file that
/// reports a length of 0 is not opened; writes replace the whole file through a temporary file in the same folder.
/// Implemented once, by <c>GuardedFiles</c> in Tenet.Cli (DECISIONS P3-1 l).
/// </summary>
public interface IGuardedFiles
{
    /// <summary>The UTF-8 text of <paramref name="path"/>, or null when it does not exist; at most <paramref name="maxBytes"/> bytes.</summary>
    Result<string?> ReadText(string baseFolder, string path, int maxBytes);

    /// <summary>Replaces <paramref name="path"/> with <paramref name="text"/> as a whole-file write, creating its folders.</summary>
    Result WriteText(string baseFolder, string path, string text, bool executable);

    /// <summary>
    /// Creates <paramref name="path"/> with <paramref name="text"/> as the same whole-file write, creating its folders, but
    /// never replaces a file: when one exists, also one that appears during the write, it fails with FileExists and writes
    /// nothing (a new rule file, SPEC.md §7.7; DECISIONS P3-9 w). The new file is not executable.
    /// </summary>
    Result CreateText(string baseFolder, string path, string text);
}
