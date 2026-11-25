namespace Tenet.Core.Storage;

/// <summary>Tenet's own database migrations, embedded in Tenet.Core as <c>Storage/Migrations/NNN_name.sql</c> (SPEC.md §5.7).</summary>
public static class TenetMigrations
{
    /// <summary>The resource name prefix of the embedded scripts (set by <c>LogicalName</c> in Tenet.Core.csproj).</summary>
    public const string ResourcePrefix = "Tenet.Core.Storage.Migrations.";

    /// <summary>Creates a reader for Tenet's embedded migrations.</summary>
    public static EmbeddedMigrationReader CreateReader() => new(typeof(TenetMigrations).Assembly, ResourcePrefix);
}
