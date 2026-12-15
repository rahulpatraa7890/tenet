namespace Tenet.Checks.Tests.RulePacks;

/// <summary>The rule pack fixtures in <c>tests/fixtures/rule-packs</c> (SPEC.md §5.8; R-TEST-11), with line feeds only.</summary>
internal static class PackFixtures
{
    public static string Read(string name) =>
        File.ReadAllText(Path.Combine(RepositoryRoot.Find(), "tests", "fixtures", "rule-packs", name)).ReplaceLineEndings("\n");
}
