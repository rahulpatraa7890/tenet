using Tenet.Cli.Tests.Capture;

namespace Tenet.Cli.Tests.Benchmark;

/// <summary>
/// The benchmark fixture written into a throw-away git repository (SPEC.md §7.23): the sources, the rules and their tests
/// committed, then the 20 changed files written over their committed copies, so <c>tenet check --changed</c> finds them
/// changed against HEAD. Made on first use only, so a skipped benchmark never writes 5,000 files.
/// </summary>
public sealed class BenchmarkRepository : IDisposable
{
    // learning.auto is off: no hook of the benchmark may start a real `tenet learn` (R-TEST-4).
    private const string Config = "version: 1\nlearning:\n  auto: false\n";

    private readonly Lazy<CaptureRepository> repository = new(Create);

    internal static BenchmarkFixture Fixture { get; } = BenchmarkFixture.Generate(BenchmarkFixture.Seed);

    /// <summary>The repository, written on first use.</summary>
    internal CaptureRepository Repository => repository.Value;

    public void Dispose()
    {
        if (repository.IsValueCreated)
        {
            repository.Value.Dispose();
        }
    }

    private static CaptureRepository Create()
    {
        var created = CaptureRepository.Create(Config);
        Write(created, new FixtureFile(".gitignore", ".tenet/tenet.db*\n.tenet/logs/\n.tenet/installed.yml\n.tenet/HANDOFF.md\n"));
        foreach (var file in Fixture.SourceFiles.Concat(Fixture.RuleFiles))
        {
            Write(created, file);
        }

        created.Git("add", "--all");
        created.Git("commit", "--quiet", "-m", "benchmark fixture");
        foreach (var file in Fixture.ChangedFiles)
        {
            Write(created, file);
        }

        return created;
    }

    private static void Write(CaptureRepository target, FixtureFile file)
    {
        var path = Path.Combine(target.Root, file.Path);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, file.Content);
    }
}
