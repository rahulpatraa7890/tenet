namespace Tenet.Core.Tests.Config;

/// <summary>Reads the config fixtures in <c>tests/fixtures/config/</c>.</summary>
internal static class ConfigFixtures
{
    public static string Read(string fileName) =>
        File.ReadAllText(Path.Combine(RepositoryRoot.Find(), "tests", "fixtures", "config", fileName));
}
