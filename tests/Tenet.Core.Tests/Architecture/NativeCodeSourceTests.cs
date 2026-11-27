using System.Text.RegularExpressions;

namespace Tenet.Core.Tests.Architecture;

/// <summary>
/// TECH_STACK.md "Native calls" (owner decision 2026-11-26): the only native call is <c>kernel32!GetShortPathNameW</c>,
/// through source-generated <c>[LibraryImport]</c> in one file. <c>AllowUnsafeBlocks</c> exists only in Tenet.Core, for
/// that generated code; hand-written source (src and tests, generated files under obj excluded) never says <c>unsafe</c>.
/// </summary>
public sealed partial class NativeCodeSourceTests
{
    private const string ShortNamesSource = "src/Tenet.Core/Repository/Win32ShortNames.cs";
    private const string CoreProject = "src/Tenet.Core/Tenet.Core.csproj";

    [Fact]
    public void NoHandWrittenSource_UsesUnsafeCode()
    {
        Assert.Empty(SourceFilesMatching(UnsafeKeyword(), "src", "tests"));
    }

    [Fact]
    public void OnlyTheShortNameLookup_DeclaresANativeCall()
    {
        Assert.Equal([ShortNamesSource], SourceFilesMatching(NativeImport(), "src", "tests"));
    }

    [Fact]
    public void TheOnlyNativeCall_IsGetShortPathNameW()
    {
        var imports = File.ReadLines(Path.Combine(RepositoryRoot.Find(), ShortNamesSource))
            .Where(line => NativeImport().IsMatch(line))
            .ToList();

        var import = Assert.Single(imports);
        Assert.Contains("[LibraryImport(\"kernel32.dll\", EntryPoint = \"GetShortPathNameW\"", import, StringComparison.Ordinal);
    }

    [Fact]
    public void OnlyTenetCore_AllowsUnsafeBlocks()
    {
        var root = RepositoryRoot.Find();
        var allowing = Directory.EnumerateFiles(root, "*.*", SearchOption.AllDirectories)
            .Where(path => path.EndsWith(".csproj", StringComparison.Ordinal) || path.EndsWith(".props", StringComparison.Ordinal)
                || path.EndsWith(".targets", StringComparison.Ordinal))
            .Select(path => Path.GetRelativePath(root, path).Replace(Path.DirectorySeparatorChar, '/'))
            .Where(path => !IsBuildOutput(path))
            .Where(path => File.ReadAllText(Path.Combine(root, path)).Contains("AllowUnsafeBlocks", StringComparison.OrdinalIgnoreCase))
            .ToList();

        Assert.Equal([CoreProject], allowing);
    }

    // Code only: comments and the text inside string and character literals may say "unsafe".
    private static List<string> SourceFilesMatching(Regex pattern, params string[] folders)
    {
        var root = RepositoryRoot.Find();
        return folders
            .SelectMany(folder => Directory.EnumerateFiles(Path.Combine(root, folder), "*.cs", SearchOption.AllDirectories))
            .Select(path => Path.GetRelativePath(root, path).Replace(Path.DirectorySeparatorChar, '/'))
            .Where(path => !IsBuildOutput(path))
            .Where(path => File.ReadLines(Path.Combine(root, path)).Any(line => pattern.IsMatch(CodeOf(line))))
            .Order(StringComparer.Ordinal)
            .ToList();
    }

    private static bool IsBuildOutput(string path) =>
        path.Contains("/obj/", StringComparison.Ordinal) || path.Contains("/bin/", StringComparison.Ordinal)
        || path.StartsWith("artifacts/", StringComparison.Ordinal) || path.StartsWith(".git/", StringComparison.Ordinal);

    private static string CodeOf(string line)
    {
        var trimmed = line.TrimStart();
        if (trimmed.StartsWith("//", StringComparison.Ordinal) || trimmed.StartsWith('*'))
        {
            return "";
        }

        return Literal().Replace(line, "\"\"");
    }

    [GeneratedRegex(@"\bunsafe\b")]
    private static partial Regex UnsafeKeyword();

    [GeneratedRegex(@"\[\s*(LibraryImport|DllImport)\b")]
    private static partial Regex NativeImport();

    // A string or character literal on one line, with its escapes.
    [GeneratedRegex(@"@?""(?:[^""\\]|\\.)*""|'(?:[^'\\]|\\.)*'")]
    private static partial Regex Literal();
}
