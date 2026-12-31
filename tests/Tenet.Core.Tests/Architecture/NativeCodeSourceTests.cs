using System.Text.RegularExpressions;

namespace Tenet.Core.Tests.Architecture;

/// <summary>
/// TECH_STACK.md "Native calls" (owner decisions 2026-11-26 and 2026-12-11, DECISIONS P2-32): the only native calls are
/// <c>kernel32!GetShortPathNameW</c>, and <c>kernel32!GetStdHandle</c> with <c>kernel32!SetHandleInformation</c>, each
/// through source-generated <c>[LibraryImport]</c> in its own one file; and, for the macOS hook-start benchmark only,
/// <c>posix_spawn</c> and the calls it needs in one test file (owner decision 2026-12-31, DECISIONS T4.12-2). <c>AllowUnsafeBlocks</c> exists only in Tenet.Core, for
/// that generated code; hand-written source (src and tests, generated files under obj excluded) never says <c>unsafe</c>.
/// </summary>
public sealed partial class NativeCodeSourceTests
{
    private const string ShortNamesSource = "src/Tenet.Core/Repository/Win32ShortNames.cs";
    private const string StandardHandlesSource = "src/Tenet.Core/Processes/StandardHandleInheritance.cs";
    private const string BenchmarkLauncherSource = "tests/Tenet.Cli.Tests/Benchmark/PosixSpawnLauncher.cs";
    private const string CoreProject = "src/Tenet.Core/Tenet.Core.csproj";

    [Fact]
    public void NoHandWrittenSource_UsesUnsafeCode()
    {
        Assert.Empty(SourceFilesMatching(UnsafeKeyword(), "src", "tests"));
    }

    [Fact]
    public void OnlyTheShortNameLookup_TheStandardHandles_AndTheBenchmarkLauncher_DeclareANativeCall()
    {
        Assert.Equal([StandardHandlesSource, ShortNamesSource, BenchmarkLauncherSource], SourceFilesMatching(NativeImport(), "src", "tests"));
    }

    [Fact]
    public void TheStandardHandleCalls_AreGetStdHandle_AndSetHandleInformation()
    {
        var imports = File.ReadLines(Path.Combine(RepositoryRoot.Find(), StandardHandlesSource))
            .Where(DeclaresNativeCode)
            .ToList();

        Assert.Equal(2, imports.Count);
        Assert.Contains("[LibraryImport(\"kernel32.dll\", EntryPoint = \"GetStdHandle\"", imports[0], StringComparison.Ordinal);
        Assert.Contains("[LibraryImport(\"kernel32.dll\", EntryPoint = \"SetHandleInformation\"", imports[1], StringComparison.Ordinal);
    }

    [Fact]
    public void TheShortNameCall_IsGetShortPathNameW()
    {
        var imports = File.ReadLines(Path.Combine(RepositoryRoot.Find(), ShortNamesSource))
            .Where(DeclaresNativeCode)
            .ToList();

        var import = Assert.Single(imports);
        Assert.Contains("[LibraryImport(\"kernel32.dll\", EntryPoint = \"GetShortPathNameW\"", import, StringComparison.Ordinal);
    }

    // Exactly these functions of libSystem, each in the one form the launcher uses: any other native call there fails.
    [Fact]
    public void TheBenchmarkLauncherCalls_ArePosixSpawn_ItsSetUp_Poll_AndWaitPid()
    {
        var imports = File.ReadLines(Path.Combine(RepositoryRoot.Find(), BenchmarkLauncherSource))
            .Where(DeclaresNativeCode)
            .Select(line => line.Trim())
            .ToList();

        Assert.Equal(
            [
                "[DllImport(LibSystem, EntryPoint = \"posix_spawn\")]",
                "[DllImport(LibSystem, EntryPoint = \"posix_spawn_file_actions_init\")]",
                "[DllImport(LibSystem, EntryPoint = \"posix_spawn_file_actions_destroy\")]",
                "[DllImport(LibSystem, EntryPoint = \"posix_spawn_file_actions_adddup2\")]",
                "[DllImport(LibSystem, EntryPoint = \"posix_spawn_file_actions_addchdir_np\")]",
                "[DllImport(LibSystem, EntryPoint = \"posix_spawnattr_init\")]",
                "[DllImport(LibSystem, EntryPoint = \"posix_spawnattr_destroy\")]",
                "[DllImport(LibSystem, EntryPoint = \"posix_spawnattr_setflags\")]",
                "[DllImport(LibSystem, EntryPoint = \"posix_spawnattr_setsigdefault\")]",
                "[DllImport(LibSystem, EntryPoint = \"poll\", SetLastError = true)]",
                "[DllImport(LibSystem, EntryPoint = \"waitpid\", SetLastError = true)]",
            ],
            imports);
        Assert.Contains(
            "    private const string LibSystem = \"/usr/lib/libSystem.B.dylib\";",
            File.ReadLines(Path.Combine(RepositoryRoot.Find(), BenchmarkLauncherSource)));
    }

    // The scanner itself, on planted lines: a native import or native library use in any spelling counts; a comment, a
    // string, or a name that only contains the word does not.
    [Theory]
    [InlineData("    [LibraryImport(\"x.dll\")]", true)]
    [InlineData("    [DllImport(\"x.dll\")]", true)]
    [InlineData("    [System.Runtime.InteropServices.DllImport(\"x.dll\")]", true)]
    [InlineData("    [Foo, DllImport(\"x.dll\")]", true)]
    [InlineData("        var handle = NativeLibrary.Load(\"x.dll\");", true)]
    [InlineData("        _ = System.Runtime.InteropServices.NativeLibrary.TryLoad(path, out _);", true)]
    [InlineData("    // DllImport in a comment", false)]
    [InlineData("        var text = \"DllImport\";", false)]
    [InlineData("    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]", false)]
    public void TheScanner_SeesEveryNativeImport(string line, bool native)
    {
        Assert.Equal(native, DeclaresNativeCode(line));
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

    private static bool DeclaresNativeCode(string line) => NativeImport().IsMatch(CodeOf(line));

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

    // Anywhere in code text: an attribute in any position or spelling, and NativeLibrary, which loads native code too.
    [GeneratedRegex(@"\b(LibraryImport|DllImport|NativeLibrary)\b")]
    private static partial Regex NativeImport();

    // A string or character literal on one line, with its escapes.
    [GeneratedRegex(@"@?""(?:[^""\\]|\\.)*""|'(?:[^'\\]|\\.)*'")]
    private static partial Regex Literal();
}
