namespace Tenet.Core.Tests.Storage;

/// <summary>A throw-away folder for one test's database file; never the real home folder (R-TEST-4).</summary>
internal sealed class TempDatabaseFolder : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "tenet-tests", Guid.NewGuid().ToString("N"));

    public TempDatabaseFolder() => Directory.CreateDirectory(folder);

    public string DatabasePath => Path.Combine(folder, "tenet.db");

    public void Dispose() => Directory.Delete(folder, recursive: true);
}
