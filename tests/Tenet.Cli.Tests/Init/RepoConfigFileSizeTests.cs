using Tenet.Cli.Init;
using Tenet.Core.Init;

namespace Tenet.Cli.Tests.Init;

// R-SEC-16, SPEC.md §7.11 (owner decision 2026-12-08): init looks at an existing .tenet/config.yml with the 64 KiB limit
// of §5.2, enforced while reading; a larger one is reported and left unchanged.
public sealed class RepoConfigFileSizeTests : IDisposable
{
    private const int Limit = 64 * 1024;

    private readonly string root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "tenet-tests-" + Guid.NewGuid().ToString("N"))).FullName;

    [Theory]
    [InlineData(Limit, InitOutcome.Unchanged)]
    [InlineData(Limit + 1, InitOutcome.Refused)]
    public void RSec16_AnExistingConfig_IsReadWithTheConfigLimit(int size, InitOutcome expected)
    {
        var path = Path.Combine(root, ".tenet", "config.yml");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var bytes = Enumerable.Repeat((byte)'#', size).ToArray();
        File.WriteAllBytes(path, bytes);

        var message = new RepoConfigFile(new GuardedFiles()).Ensure(root);

        Assert.Equal(expected, message.Outcome);
        Assert.Equal(bytes, File.ReadAllBytes(path));
    }

    public void Dispose() => Directory.Delete(root, recursive: true);
}
