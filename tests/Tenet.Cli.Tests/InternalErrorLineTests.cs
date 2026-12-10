using Tenet.Core.Storage;

namespace Tenet.Cli.Tests;

/// <summary>The line the CLI's top-level catch prints for a failure inside Tenet (exit 3, SPEC.md §4).</summary>
public sealed class InternalErrorLineTests
{
    // A published tenet without its native SQLite library names the missing library, not a bare
    // "internal error (TypeInitializationException)".
    [Fact]
    public void SqliteLibraryUnavailable_NamesTheLibrary()
    {
        var missing = new SqliteLibraryUnavailableException(new DllNotFoundException("e_sqlite3"));

        var line = CompositionRoot.InternalErrorLine(missing);

        Assert.Equal($"tenet: {missing.Message}.", line);
        Assert.StartsWith("tenet: the native SQLite library e_sqlite3 could not be loaded", line, StringComparison.Ordinal);
        Assert.Contains("e_sqlite3", line, StringComparison.Ordinal);
    }

    // R-ERR-5: any other exception shows only its kind; its text could quote file content.
    [Fact]
    public void OtherException_ShowsOnlyItsKind()
    {
        var line = CompositionRoot.InternalErrorLine(new InvalidOperationException("secret file text"));

        Assert.Equal("tenet: internal error (InvalidOperationException).", line);
    }
}
