using Tenet.Core.Storage;

namespace Tenet.Core.Tests.Storage;

// SPEC.md §5.7: migrations are numbered SQL scripts embedded as resources. This test project embeds its own scripts
// (see the .csproj), so the reader is tested without the product's migrations.
public sealed class EmbeddedMigrationReaderTests
{
    private const string TestPrefix = "Tenet.Core.Tests.Storage.TestMigrations.";
    private const string BadPrefix = "Tenet.Core.Tests.Storage.BadMigrations.";

    [Fact]
    public void Read_ReturnsEveryScriptUnderThePrefix_WithItsNumberAndName()
    {
        var migrations = Reader(TestPrefix).Read();

        Assert.Equal([1, 2], migrations.Select(m => m.Version));
        Assert.Equal(["create_notes", "add_first_note"], migrations.Select(m => m.Name));
        Assert.Contains("CREATE TABLE notes", migrations[0].Sql, StringComparison.Ordinal);
    }

    [Fact]
    public void Read_WithAPrefixThatMatchesNothing_ReturnsEmpty()
    {
        Assert.Empty(Reader("Tenet.Core.Tests.Storage.Nothing.").Read());
    }

    // A script without a number is a packaging bug, not a user error, so it throws.
    [Fact]
    public void Read_AScriptWithoutANumber_Throws()
    {
        Assert.Throws<InvalidOperationException>(() => Reader(BadPrefix).Read());
    }

    // SPEC.md §5.7 and S-5: scripts are numbered NNN (001, 002, ...), so name order and number order agree.
    [Fact]
    public void Read_AScriptWithoutAThreeDigitNumber_Throws()
    {
        Assert.Throws<InvalidOperationException>(() => Reader("Tenet.Core.Tests.Storage.ShortNumberMigrations.").Read());
    }

    private static EmbeddedMigrationReader Reader(string prefix) =>
        new(typeof(EmbeddedMigrationReaderTests).Assembly, prefix);
}
