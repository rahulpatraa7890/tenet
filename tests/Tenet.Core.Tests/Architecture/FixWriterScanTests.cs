namespace Tenet.Core.Tests.Architecture;

/// <summary>
/// FR-24, SPEC.md §7.19 step 5: no hook and no CI run ever applies a fix. The <c>tenet fix</c> file writer and its service
/// are built only by the <c>tenet fix</c> verb, so the sources are searched: no file outside the fix code, the fix verb
/// and the CLI's composition root (which builds the verb's graph) names them, and the hooks' composition root never does.
/// </summary>
public sealed class FixWriterScanTests
{
    private static readonly string[] FixTypes = ["FileFixer", "FixService", "FixHitFinder"];

    // Where the fix types may be named: their own folder, the verb, and the one composition root that builds the verb.
    private static readonly string[] Allowed = ["src/Tenet.Checks/Fixes/", "src/Tenet.Cli/Fix/", "src/Tenet.Cli/CompositionRoot.cs"];

    [Fact]
    public void FR24_OnlyTheFixVerb_BuildsTheFixWriter()
    {
        var offenders = Sources()
            .Where(path => !Allowed.Any(allowed => path.StartsWith(allowed, StringComparison.Ordinal)))
            .Where(path => Names(path))
            .ToList();

        Assert.Empty(offenders);
    }

    [Fact]
    public void FR24_TheHookCompositionRoot_NeverNamesTheFixWriter()
    {
        Assert.Contains("src/Tenet.Cli/HookCompositionRoot.cs", Sources());
        Assert.False(Names("src/Tenet.Cli/HookCompositionRoot.cs"));
    }

    [Fact]
    public void TheScan_FindsTheFixWriterWhereItIsBuilt() => Assert.True(Names("src/Tenet.Cli/CompositionRoot.cs"));

    private static List<string> Sources()
    {
        var root = RepositoryRoot.Find();
        return [.. Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories)
            .Select(path => Path.GetRelativePath(root, path).Replace('\\', '/'))
            .Where(path => !path.Contains("/obj/", StringComparison.Ordinal) && !path.Contains("/bin/", StringComparison.Ordinal))];
    }

    private static bool Names(string path)
    {
        var text = File.ReadAllText(Path.Combine(RepositoryRoot.Find(), path));
        return FixTypes.Any(type => text.Contains(type, StringComparison.Ordinal));
    }
}
