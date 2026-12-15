using System.Text;
using System.Text.Json;
using Tenet.Checks.RulePacks;
using Tenet.Cli.Init;
using Tenet.Cli.Tests.Init;
using Tenet.Core.Checks;
using Tenet.Core.Results;

namespace Tenet.Cli.Tests.RulePacks;

/// <summary>
/// <see cref="IRulePackStore"/> over real files with the real <see cref="GuardedFiles"/> (SPEC.md §5.7, §5.8; DECISIONS
/// P3-13 (3), (4), (5); R-SEC-6, R-SEC-16, R-SEC-17). A pack is untrusted (FR-19): an oversized, non-UTF-8 or linked pack
/// is not read, and a pack is never written through a link or into a folder that does not exist (R-TEST-11).
/// </summary>
public sealed class YamlRulePackStoreTests : IDisposable
{
    private const int OneMiB = 1024 * 1024;

    private readonly string folder = Directory.CreateTempSubdirectory("tenet-tests-packs-").FullName;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static YamlRulePackStore Store => new(new GuardedFiles());

    private string PackPath => Path.Combine(folder, "acme-rules.yml");

    public void Dispose()
    {
        foreach (var entry in new DirectoryInfo(folder).EnumerateFileSystemInfos().Where(entry => entry.LinkTarget is not null).ToList())
        {
            entry.Delete();
        }

        Directory.Delete(folder, recursive: true);
    }

    [Fact]
    public async Task FR25_AWrittenPack_ReadsBack()
    {
        Assert.True((await Store.WriteAsync(PackPath, Pack(), Token)).IsSuccess);

        var read = await Store.ReadAsync(PackPath, Token);

        Assert.True(read.IsSuccess, read.IsSuccess ? null : read.Error.Message);
        Assert.Equal("acme-rules", read.Value.Name);
        var rule = Assert.Single(read.Value.Entries).Rule!;
        Assert.Equal(("no-console", "Use the logger.", "{\"pattern\":\"console.log($$$)\"}"), (rule.Id, rule.Message, rule.Check.Rule.GetRawText()));
        Assert.Equal(["logger.info(1);"], rule.Valid);
        Assert.Equal(["console.log(1);"], rule.Invalid);
    }

    // SPEC.md §5.7: an existing file is replaced as a whole.
    [Fact]
    public async Task FR25_AnExistingFile_IsReplaced()
    {
        File.WriteAllText(PackPath, new string('x', 10_000));

        Assert.True((await Store.WriteAsync(PackPath, Pack(), Token)).IsSuccess);

        Assert.StartsWith("version: 1\n", File.ReadAllText(PackPath), StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR25_AMissingPack_IsFileNotFound()
    {
        var read = await Store.ReadAsync(PackPath, Token);

        Assert.Equal(ErrorCode.FileNotFound, read.Error.Code);
    }

    // R-SEC-16: the 1 MiB cap is enforced while reading; one byte over is refused without echoing the text.
    [Fact]
    public async Task FR25_APackOfOneMiB_IsRead_AndOneByteMore_IsRefused()
    {
        var text = PackText();
        var padded = text + "#" + new string('x', OneMiB - Encoding.UTF8.GetByteCount(text) - 2) + "\n";
        File.WriteAllText(PackPath, padded);
        Assert.Equal(OneMiB, new FileInfo(PackPath).Length);
        Assert.True((await Store.ReadAsync(PackPath, Token)).IsSuccess);

        File.WriteAllText(PackPath, padded + "\n");
        var read = await Store.ReadAsync(PackPath, Token);

        Assert.Equal(ErrorCode.ConfigInvalid, read.Error.Code);
        Assert.Contains("larger than 1048576 bytes or is not UTF-8 text", read.Error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("xxx", read.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR25_APackThatIsNotUtf8_IsRefused()
    {
        var bytes = Encoding.UTF8.GetBytes(PackText()).ToList();
        bytes.InsertRange(bytes.IndexOf((byte)'N'), new byte[] { 0xC3, 0x28, 0xFF });
        File.WriteAllBytes(PackPath, [.. bytes]);

        var read = await Store.ReadAsync(PackPath, Token);

        Assert.Equal(ErrorCode.ConfigInvalid, read.Error.Code);
        Assert.Contains("not UTF-8 text", read.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR25_AnEmptyPack_IsUnreadable()
    {
        File.WriteAllText(PackPath, string.Empty);

        var read = await Store.ReadAsync(PackPath, Token);

        Assert.Equal(ErrorCode.ConfigInvalid, read.Error.Code);
    }

    // DECISIONS P3-13 (5): a pack that is a link is not read, whatever it points to.
    [Fact]
    public async Task FR25_APackThatIsAFileLink_IsRefused()
    {
        var target = Path.Combine(folder, "target.yml");
        File.WriteAllText(target, PackText());
        TestLinks.File(PackPath, target);

        var read = await Store.ReadAsync(PackPath, Token);

        Assert.Equal(ErrorCode.PathIsLink, read.Error.Code);
        Assert.DoesNotContain(folder, read.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR25_APackThatIsAFolder_IsUnreadable()
    {
        Directory.CreateDirectory(PackPath);

        var read = await Store.ReadAsync(PackPath, Token);

        Assert.False(read.IsSuccess);
        Assert.Equal(ErrorCode.ConfigInvalid, read.Error.Code);
    }

    // DECISIONS P3-13 (4): Tenet never opens a FIFO, which would wait for a writer; it reports a length of 0.
    [Fact]
    public async Task FR25_APackThatIsAFifo_IsNotOpened()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no FIFO in the file system.");
        Assert.Equal(0, await Fifo.CreateAsync(PackPath));

        var read = await Store.ReadAsync(PackPath, Token).WaitAsync(TimeSpan.FromSeconds(10), Token);

        Assert.Equal(ErrorCode.ConfigInvalid, read.Error.Code);
    }

    // R-SEC-6: the pack named by --out is never written through a link; the link's target is kept.
    [Fact]
    public async Task FR25_WritingOverAFileLink_IsRefused_AndTheTargetIsKept()
    {
        var target = Path.Combine(folder, "target.yml");
        File.WriteAllText(target, "kept");
        TestLinks.File(PackPath, target);

        var written = await Store.WriteAsync(PackPath, Pack(), Token);

        Assert.Equal(ErrorCode.PathIsLink, written.Error.Code);
        Assert.Equal("kept", File.ReadAllText(target));
    }

    // DECISIONS P3-13 (3): the folder of --out is not created.
    [Fact]
    public async Task FR25_WritingIntoAMissingFolder_IsRefused_AndNoFolderIsCreated()
    {
        var path = Path.Combine(folder, "missing", "acme-rules.yml");

        var written = await Store.WriteAsync(path, Pack(), Token);

        Assert.Equal(ErrorCode.FileNotFound, written.Error.Code);
        Assert.False(Directory.Exists(Path.Combine(folder, "missing")));
    }

    // SPEC.md §5.8: a pack that would be over 1 MiB is not written, so every written pack can be read.
    [Fact]
    public async Task FR25_APackOverOneMiB_IsNotWritten()
    {
        var big = Pack() with
        {
            Rules = [.. Enumerable.Range(0, 20).Select(index => Rule($"rule-{index}", [.. Enumerable.Repeat("a();" + new string(' ', 60_000), 1)]))],
        };

        var written = await Store.WriteAsync(PackPath, big, Token);

        Assert.Equal(ErrorCode.ConfigInvalid, written.Error.Code);
        Assert.Contains("larger than 1 MiB", written.Error.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(PackPath));
    }

    // A pack whose text would read back as another pack (here an id that is not a slug) is not written.
    [Fact]
    public async Task FR25_APackThatWouldNotReadBack_IsNotWritten()
    {
        var written = await Store.WriteAsync(PackPath, Pack() with { Rules = [Rule("../x", ["a();"])] }, Token);

        Assert.Equal(ErrorCode.ConfigInvalid, written.Error.Code);
        Assert.False(File.Exists(PackPath));
    }

    private static RulePack Pack() => new("acme-rules", new DateOnly(2026, 12, 14), [Rule("no-console", ["console.log(1);"])]);

    private static PackedRule Rule(string id, IReadOnlyList<string> invalid)
    {
        using var rule = JsonDocument.Parse("""{"pattern":"console.log($$$)"}""");
        return new PackedRule(
            id, "No console.log in src.", "Logs go through the logger.", new RuleCheck(id, "typescript", ["src/**"], rule.RootElement.Clone()),
            null, "Use the logger.", ["logger.info(1);"], invalid);
    }

    private static string PackText() => """
        version: 1
        name: acme-rules
        exported_at: 2026-12-14
        rules:
        - id: no-console
          summary: No console.log in src.
          rationale: Logs go through the logger.
          check: { engine: ast-grep, language: typescript, files: [src/**], rule: { pattern: console.log($$$) } }
          message: Use the logger.
          tests: { valid: [logger.info(1);], invalid: [console.log(1);] }

        """.ReplaceLineEndings("\n");
}
