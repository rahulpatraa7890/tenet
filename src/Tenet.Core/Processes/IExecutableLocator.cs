using Tenet.Core.Results;

namespace Tenet.Core.Processes;

/// <summary>
/// Finds the full path of a program Tenet starts by name, such as git, so the operating system never searches for it:
/// Windows would look in the current folder before PATH, and .NET on Unix does too, and for a hook or verb the current
/// folder is the repository, which is untrusted (R-SEC-9; SPEC.md §7.13; DECISIONS G4-b).
/// </summary>
public interface IExecutableLocator
{
    /// <summary>
    /// The full path of the program <paramref name="name"/>, a bare file name with no folder. Fails with
    /// <see cref="ErrorCode.ProcessStartFailed"/>, as a start of a missing program does, when it is not found or the
    /// name is not one it may look for.
    /// </summary>
    Result<string> Locate(string name);
}
