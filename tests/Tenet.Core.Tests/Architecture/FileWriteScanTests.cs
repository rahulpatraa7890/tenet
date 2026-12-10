using System.Text.RegularExpressions;

namespace Tenet.Core.Tests.Architecture;

/// <summary>
/// R-SEC-17, SPEC.md §5.7 (owner decision 2026-12-08, T1.19): only <c>GuardedFiles</c> writes a file. The banned-API list
/// stops every write, move and delete method, but a <c>FileStream</c> constructor cannot be banned by its arguments
/// without also banning reads, so the sources are searched for a write mode or write access instead.
/// </summary>
public sealed partial class FileWriteScanTests
{
    // The one class that writes files; SQLite and the Serilog sink write their own files through their libraries.
    private const string Writer = "src/Tenet.Cli/Init/GuardedFiles.cs";

    [Fact]
    public void RSec17_NoSourceFileButTheWriter_OpensAFileForWriting()
    {
        var root = RepositoryRoot.Find();
        var offenders = Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories)
            .Select(path => Path.GetRelativePath(root, path).Replace('\\', '/'))
            .Where(path => !path.Contains("/obj/", StringComparison.Ordinal) && !path.Contains("/bin/", StringComparison.Ordinal))
            .Where(path => path != Writer && WriteMode().IsMatch(File.ReadAllText(Path.Combine(root, path))))
            .ToList();

        Assert.Empty(offenders);
    }

    [Theory]
    [InlineData("new FileStream(path, FileMode.Create, FileAccess.Write)", true)]
    [InlineData("FileMode.Append", true)]
    [InlineData("FileMode.OpenOrCreate", true)]
    [InlineData("FileMode.Truncate", true)]
    [InlineData("FileMode.CreateNew", true)]
    [InlineData("FileAccess.ReadWrite", true)]
    [InlineData("new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)", false)]
    public void WriteMode_FindsEveryWriteModeAndAccess_AndNoRead(string code, bool found) =>
        Assert.Equal(found, WriteMode().IsMatch(code));

    [Fact]
    public void TheWriter_StillUsesAWriteMode() =>
        Assert.Matches(WriteMode(), File.ReadAllText(Path.Combine(RepositoryRoot.Find(), Writer)));

    // FileShare.ReadWrite only lets others write; it is not matched.
    [GeneratedRegex(@"\bFileMode\.(Create|CreateNew|Append|Truncate|OpenOrCreate)\b|\bFileAccess\.(Write|ReadWrite)\b")]
    private static partial Regex WriteMode();
}
