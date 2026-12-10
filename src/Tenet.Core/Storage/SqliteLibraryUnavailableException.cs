namespace Tenet.Core.Storage;

/// <summary>
/// The native SQLite library (e_sqlite3) that ships beside the tenet executable is missing or cannot be loaded, so no
/// database can be opened (TECH_STACK.md, SPEC.md §2). Its message is fixed text, safe to show (R-ERR-5), lower case and
/// without a final period, so it reads inside Tenet's warning lines: a hook fails open with it, other verbs exit 3 with
/// it, and <c>tenet doctor</c> reports a failed database check instead (SPEC.md §4, §7.14).
/// </summary>
public sealed class SqliteLibraryUnavailableException : Exception
{
    private const string Text =
        "the native SQLite library e_sqlite3 could not be loaded: it must be beside the tenet executable " +
        "(e_sqlite3.dll on Windows, libe_sqlite3.so on Linux, libe_sqlite3.dylib on macOS); " +
        "reinstall Tenet with every file of its release archive";

    /// <summary>Creates the exception for the load failure <paramref name="innerException"/>.</summary>
    public SqliteLibraryUnavailableException(Exception innerException)
        : base(Text, innerException)
    {
    }
}
