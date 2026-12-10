using System.Text;
using Tenet.Cli.Init;
using Tenet.Core.Init;

namespace Tenet.Cli.Tests.Init;

// R-SEC-16, SPEC.md §7.11 (owner decision 2026-12-08): .tenet/installed.yml is read with a limit of 64 KiB in bytes,
// enforced while reading; a larger one is treated as a record Tenet did not write.
public sealed class InstalledRecordSizeTests : IDisposable
{
    private const int Limit = 64 * 1024;
    private const string Record = "version: 1\nclaude_folder: true\n";

    private readonly string root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "tenet-tests-" + Guid.NewGuid().ToString("N"))).FullName;

    [Fact]
    public void RSec16_ARecordOfExactlyTheLimit_IsRead()
    {
        WriteRecord(Padded(Limit));

        var read = new InstalledRecord(new GuardedFiles()).Read(root);

        Assert.True(read.IsSuccess, read.IsSuccess ? null : read.Error.Message);
        Assert.Contains(InstalledItem.ClaudeFolder, read.Value);
    }

    [Fact]
    public void RSec16_ARecordOneByteOverTheLimit_IsRefused()
    {
        WriteRecord(Padded(Limit + 1));

        Assert.False(new InstalledRecord(new GuardedFiles()).Read(root).IsSuccess);
    }

    // The limit counts bytes, not characters: two-byte characters reach it with half as many characters.
    [Fact]
    public void RSec16_TheLimitCountsBytesNotCharacters()
    {
        WriteRecord(Encoding.UTF8.GetBytes(Record + "# " + new string('é', 40_000) + "\n"));

        Assert.False(new InstalledRecord(new GuardedFiles()).Read(root).IsSuccess);
    }

    public void Dispose() => Directory.Delete(root, recursive: true);

    // The record, then a comment line that brings it to exactly `size` bytes.
    private static byte[] Padded(int size)
    {
        var head = Record + "# ";
        return Encoding.UTF8.GetBytes(head + new string('x', size - head.Length - 1) + "\n");
    }

    private void WriteRecord(byte[] bytes)
    {
        Directory.CreateDirectory(Path.Combine(root, ".tenet"));
        File.WriteAllBytes(Path.Combine(root, ".tenet", "installed.yml"), bytes);
    }
}
