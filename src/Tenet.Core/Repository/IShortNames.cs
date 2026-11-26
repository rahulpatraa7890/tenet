namespace Tenet.Core.Repository;

/// <summary>
/// The Windows 8.3 short names of files and folders (SPEC.md §5.7): git can write a committed <c>TENET~1/tenet.db</c>
/// through the short alias of <c>.tenet</c> without listing <c>.tenet/tenet.db</c>, so the tracked check asks about
/// both spellings. Injected, so tests can fake it.
/// </summary>
public interface IShortNames
{
    /// <summary>
    /// The short name of the last part of <paramref name="fullPath"/>, or null when it has none that differs from its
    /// name: not Windows, 8.3 names off on that volume, or no such file or folder.
    /// </summary>
    string? Of(string fullPath);
}
