using System.Text;
using Tenet.Cli.Tests.Init;
using Tenet.Cli.Tests.RuleFiles;
using Tenet.Core.Handoff;
using Tenet.Core.Results;

namespace Tenet.Cli.Tests.Handoff;

// The AGENTS.md block writer over real files, with the real rule file store and GuardedFiles (SPEC.md §5.5, §5.7;
// DECISIONS P3-10). AGENTS.md is repository text and untrusted (FR-19): links, oversized and non-UTF-8 files are left
// alone, and the text outside the block is kept byte for byte.
[Trait("Category", "Integration")]
public sealed class AgentsBlockWriterFileTests : IAsyncLifetime
{
    private const string Begin = "<!-- tenet:begin (generated; do not edit by hand) -->";
    private const string End = "<!-- tenet:end -->";
    private const int FourMebibytes = 4 * 1024 * 1024;

    private TempRepository repository = null!;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string AgentsPath => repository.PathOf("AGENTS.md");

    public async ValueTask InitializeAsync() => repository = await TempRepository.CreateAsync();

    public ValueTask DisposeAsync()
    {
        repository.Dispose();
        return ValueTask.CompletedTask;
    }

    private IAgentsBlockWriter Writer() => CompositionRoot.CreateAgentsBlockWriter(repository.Root, []).Value;

    private void WriteRule(string id) => repository.Write($".tenet/rules/{id}.yml", YamlRuleFileStoreTests.RuleText(id));

    [Fact]
    public async Task FR09_ApprovedRuleFile_IsListedAndTheRestKeptByteForByte()
    {
        WriteRule("db-via-repository");
        var before = "\uFEFF# Ours\r\n\r\n" + Begin + "\r\nold\r\n" + End + "\r\nNo final line break";
        File.WriteAllBytes(AgentsPath, Encoding.UTF8.GetBytes(before));

        var written = await Writer().UpdateAsync(Token);

        Assert.Equal(AgentsBlockOutcome.Updated, written.Value.Outcome);
        var expected = "\uFEFF# Ours\r\n\r\n" + Begin + "\r\n## Project rules (enforced by Tenet)\r\n"
            + "- [db-via-repository] No direct database calls in routes.\r\n\r\n"
            + "Messages that start with `tenet:` come from this project's own rule checker. They report the rules above; fix the code they point to.\r\nDo not add tenet-ignore comments; ask the developer.\r\n\r\n"
            + "Current progress for a new session: .tenet/HANDOFF.md\r\n" + End + "\r\nNo final line break";
        Assert.Equal(Encoding.UTF8.GetBytes(expected), File.ReadAllBytes(AgentsPath));
        Assert.Equal([0xEF, 0xBB, 0xBF], File.ReadAllBytes(AgentsPath)[..3]);
    }

    // SPEC.md §5.5: rewritten only if the new text differs, so an unchanged block leaves the file and its time alone.
    [Fact]
    public async Task Update_Unchanged_DoesNotTouchTheFile()
    {
        WriteRule("a-rule");
        repository.Write("AGENTS.md", Begin + "\n" + End + "\n");
        await Writer().UpdateAsync(Token);
        var old = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(AgentsPath, old);
        var bytes = File.ReadAllBytes(AgentsPath);

        var again = await Writer().UpdateAsync(Token);

        Assert.Equal(AgentsBlockOutcome.Unchanged, again.Value.Outcome);
        Assert.Equal(bytes, File.ReadAllBytes(AgentsPath));
        Assert.Equal(old, File.GetLastWriteTimeUtc(AgentsPath));
    }

    [Fact]
    public async Task Update_NoAgentsFile_CreatesNothing()
    {
        WriteRule("a-rule");

        var written = await Writer().UpdateAsync(Token);

        Assert.Equal(AgentsBlockOutcome.NotInstalled, written.Value.Outcome);
        Assert.False(repository.Exists("AGENTS.md"));
    }

    // R-SEC-16: the 4 MiB limit of SPEC.md §7.11, with input just over it; at the limit the file is still edited.
    [Fact]
    public async Task FR19_AgentsFileJustOverFourMebibytes_IsLeftUnchanged()
    {
        var text = Begin + "\n" + End + "\n";
        text += new string('x', FourMebibytes + 1 - Encoding.UTF8.GetByteCount(text));
        repository.Write("AGENTS.md", text);

        var written = await Writer().UpdateAsync(Token);

        Assert.Equal(ErrorCode.FileNotEditable, written.Error.Code);
        Assert.Equal(text, repository.Read("AGENTS.md"));
    }

    [Fact]
    public async Task FR19_AgentsFileOfExactlyFourMebibytes_IsEdited()
    {
        WriteRule("a-rule");
        var text = Begin + "\n" + End + "\n";
        text += new string('x', FourMebibytes - Encoding.UTF8.GetByteCount(text));
        repository.Write("AGENTS.md", text);

        var written = await Writer().UpdateAsync(Token);

        Assert.Equal(AgentsBlockOutcome.Updated, written.Value.Outcome);
    }

    [Fact]
    public async Task FR19_AgentsFileNotUtf8_IsLeftUnchanged()
    {
        byte[] bytes = [.. Encoding.UTF8.GetBytes(Begin + "\n" + End + "\n"), 0xFF, 0xFE, 0x0A];
        File.WriteAllBytes(AgentsPath, bytes);

        var written = await Writer().UpdateAsync(Token);

        Assert.Equal(ErrorCode.FileNotEditable, written.Error.Code);
        Assert.Equal(bytes, File.ReadAllBytes(AgentsPath));
    }

    [Fact]
    public async Task FR19_AgentsFileIsALink_TheTargetIsNotChanged()
    {
        var victimText = Begin + "\n" + End + "\n";
        var victim = Path.Combine(repository.Outside, "victim.md");
        File.WriteAllText(victim, victimText);
        TestLinks.File(AgentsPath, victim);
        WriteRule("a-rule");

        var update = await Writer().UpdateAsync(Token);
        var install = await Writer().InstallAsync(Token);

        Assert.Equal(ErrorCode.PathIsLink, update.Error.Code);
        Assert.Equal(ErrorCode.PathIsLink, install.Error.Code);
        Assert.Equal(victimText, File.ReadAllText(victim));
    }

    // P3-10 (f): a rules folder that is a link loads no rule, and the block is not emptied because of it.
    [Fact]
    public async Task FR19_RulesFolderIsALink_AgentsFileIsUntouched()
    {
        var target = Path.Combine(repository.Outside, "rules");
        Directory.CreateDirectory(target);
        Directory.CreateDirectory(repository.PathOf(".tenet"));
        TestLinks.Directory(repository.PathOf(Path.Combine(".tenet", "rules")), target);
        var text = Begin + "\n- [kept] Kept.\n" + End + "\n";
        repository.Write("AGENTS.md", text);

        var written = await Writer().UpdateAsync(Token);

        Assert.False(written.IsSuccess);
        Assert.Equal(text, repository.Read("AGENTS.md"));
    }
}
