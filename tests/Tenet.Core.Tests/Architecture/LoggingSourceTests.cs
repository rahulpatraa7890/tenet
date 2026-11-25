using System.Text.RegularExpressions;

namespace Tenet.Core.Tests.Architecture;

/// <summary>
/// SPEC.md §5.9: only the sink adapter uses the Serilog namespace, so nothing else can hand Serilog unredacted text,
/// and only the composition root creates a logger factory (R-PAT-11).
/// </summary>
public sealed partial class LoggingSourceTests
{
    private const string SerilogSink = "src/Tenet.Cli/Logging/SerilogLogSink.cs";
    private const string CompositionRoot = "src/Tenet.Cli/CompositionRoot.cs";

    [Fact]
    public void OnlyTheSinkAdapter_UsesTheSerilogNamespace()
    {
        Assert.Equal([SerilogSink], SourceFilesMatching(SerilogUse()));
    }

    [Fact]
    public void OnlyTheCompositionRoot_CreatesALoggerFactory()
    {
        Assert.Equal([CompositionRoot], SourceFilesMatching(LoggerFactoryCreation()));
    }

    // Code lines only: a comment may name Serilog.
    private static List<string> SourceFilesMatching(Regex pattern)
    {
        var root = RepositoryRoot.Find();
        return Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories)
            .Select(path => Path.GetRelativePath(root, path).Replace(Path.DirectorySeparatorChar, '/'))
            .Where(path => !path.Contains("/obj/", StringComparison.Ordinal) && !path.Contains("/bin/", StringComparison.Ordinal))
            .Where(path => File.ReadLines(Path.Combine(root, path)).Any(line => !IsComment(line) && pattern.IsMatch(line)))
            .Order(StringComparer.Ordinal)
            .ToList();
    }

    private static bool IsComment(string line)
    {
        var trimmed = line.TrimStart();
        return trimmed.StartsWith("//", StringComparison.Ordinal) || trimmed.StartsWith('*');
    }

    [GeneratedRegex(@"\bSerilog\b")]
    private static partial Regex SerilogUse();

    [GeneratedRegex(@"\bnew\s+LoggerFactory\s*\(|\bLoggerFactory\s*\.\s*Create\s*\(")]
    private static partial Regex LoggerFactoryCreation();
}
