using Tenet.Core.Results;

namespace Tenet.Core.Processes;

/// <summary>
/// Lets the developer edit a text in <c>$EDITOR</c> (SPEC.md §6, §7.7; DECISIONS P3-9 (b), (j), (k)): the text goes into a
/// temporary file, the editor gets that file's path as its only argument, and the file is read back and deleted.
/// </summary>
public interface ITextEditor
{
    /// <summary>
    /// The text after the developer edited <paramref name="text"/>. Fails with EditorUnavailable when <c>EDITOR</c> is not
    /// set, with EditorFailed when the editor did not start or exited with a code other than 0, and with the file's error
    /// when the temporary file cannot be written or read back.
    /// </summary>
    Task<Result<string>> EditAsync(string text, CancellationToken cancellationToken);
}
