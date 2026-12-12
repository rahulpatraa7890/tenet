using Tenet.Core.Domain;
using Tenet.Core.Handoff;
using Tenet.Core.Redaction;
using Tenet.Core.Results;
using Tenet.Handoff.AgentsBlock;
using static VerifyXunit.Verifier;

namespace Tenet.Handoff.Tests.AgentsBlock;

// SPEC.md §5.5 and its block rules (DECISIONS P3-10): which rules the block lists, in what order, with what text, and
// that AGENTS.md is written only when the text changes, only by init when the file or block is missing.
public sealed class AgentsBlockWriterTests
{
    private const string Root = "/repo";
    private const string Begin = "<!-- tenet:begin (generated; do not edit by hand) -->";
    private const string End = "<!-- tenet:end -->";

    private static readonly string AgentsPath = Path.Combine(Root, "AGENTS.md");

    private readonly FakeRuleFileStore rules = new();
    private readonly FakeGuardedFiles files = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private AgentsBlockWriter Writer(params string[] extraPatterns) =>
        new(Root, rules, files, Redactor.Create(extraPatterns).Value);

    private string Agents => files.Texts[AgentsPath];

    [Fact]
    public async Task FR09_ApprovedRules_AreListedInTheBlock()
    {
        rules.Rules.Add(FakeRuleFileStore.Rule("db-via-repository", RuleMode.Warn, "Use the repository layer."));
        files.Texts[AgentsPath] = $"# Ours\n\n{Begin}\nold\n{End}\n";

        var written = await Writer().UpdateAsync(Token);

        Assert.Equal(AgentsBlockOutcome.Updated, written.Value.Outcome);
        Assert.Contains("## Project rules (enforced by Tenet)\n- [db-via-repository] Use the repository layer.\n\nMessages", Agents, StringComparison.Ordinal);
        Assert.StartsWith("# Ours\n\n" + Begin + "\n", Agents, StringComparison.Ordinal);
        Assert.EndsWith(End + "\n", Agents, StringComparison.Ordinal);
    }

    // SPEC.md §4.1: only warn and block rules are listed; R-CODE-12: ordinal by id, whatever order the files load in.
    [Fact]
    public async Task FR17_OnlyWarnAndBlockRules_AreListedOrdinalById()
    {
        rules.Rules.AddRange(
        [
            FakeRuleFileStore.Rule("b-rule", RuleMode.Block, "B."),
            FakeRuleFileStore.Rule("off-rule", RuleMode.Off, "Off."),
            FakeRuleFileStore.Rule("a-rule", RuleMode.Warn, "A."),
            FakeRuleFileStore.Rule("shadow-rule", RuleMode.Shadow, "Shadow."),
            FakeRuleFileStore.Rule("a-rule-2", RuleMode.Warn, "A2."),
        ]);
        files.Texts[AgentsPath] = $"{Begin}\n{End}\n";

        await Writer().UpdateAsync(Token);

        Assert.Contains("\n- [a-rule] A.\n- [a-rule-2] A2.\n- [b-rule] B.\n\n", Agents, StringComparison.Ordinal);
        Assert.DoesNotContain("off-rule", Agents, StringComparison.Ordinal);
        Assert.DoesNotContain("shadow-rule", Agents, StringComparison.Ordinal);
    }

    // R-TEST-5: the block with rules is kept as a Verify snapshot.
    [Fact]
    public async Task Update_WithRules_MatchesTheSnapshot()
    {
        rules.Rules.Add(FakeRuleFileStore.Rule("no-console-log", RuleMode.Block, "Use the logger, not console.log."));
        rules.Rules.Add(FakeRuleFileStore.Rule("db-via-repository", RuleMode.Warn, "Route files must not call the database directly; use the repository layer."));
        files.Texts[AgentsPath] = $"{Begin}\n{End}\n";

        await Writer().UpdateAsync(Token);

        await Verify(Agents).UseFileName("AgentsBlock.with-rules");
    }

    // P3-10 (d): every summary goes through the redactor first, with the repository's own extra patterns too.
    [Fact]
    public async Task Update_SummaryWithASecret_IsRedacted()
    {
        rules.Rules.Add(FakeRuleFileStore.Rule("a-rule", RuleMode.Warn, "Never use ghp_abcdefghijklmnopqrstuvwxyz0123456789 or ACME-INTERNAL-42."));
        files.Texts[AgentsPath] = $"{Begin}\n{End}\n";

        await Writer("ACME-INTERNAL-[0-9]+").UpdateAsync(Token);

        Assert.DoesNotContain("ghp_abcdefghijklmnopqrstuvwxyz0123456789", Agents, StringComparison.Ordinal);
        Assert.DoesNotContain("ACME-INTERNAL-42", Agents, StringComparison.Ordinal);
        Assert.Contains("- [a-rule] Never use [REDACTED:", Agents, StringComparison.Ordinal);
    }

    // SPEC.md §5.5: rewritten only if the new text differs, so a second run touches nothing.
    [Fact]
    public async Task Update_TextUnchanged_WritesNothing()
    {
        rules.Rules.Add(FakeRuleFileStore.Rule("a-rule", RuleMode.Warn));
        files.Texts[AgentsPath] = $"{Begin}\n{End}\n";
        await Writer().UpdateAsync(Token);
        var writes = files.Writes;

        var again = await Writer().UpdateAsync(Token);

        Assert.Equal(AgentsBlockOutcome.Unchanged, again.Value.Outcome);
        Assert.Equal(writes, files.Writes);
    }

    // A block edited by hand is put back on the next rewrite; only the text between the markers changes.
    [Fact]
    public async Task Update_BlockEditedByHand_IsRestoredAndTheRestKept()
    {
        files.Texts[AgentsPath] = $"\uFEFFtop\r\n{Begin}\r\n- [mine] My own rule.\r\n{End}\r\nbottom";

        var written = await Writer().UpdateAsync(Token);

        Assert.Equal(AgentsBlockOutcome.Updated, written.Value.Outcome);
        Assert.Equal("\uFEFFtop\r\n" + AgentsBlockText.Render([], "\r\n") + "\r\nbottom", Agents);
    }

    // P3-10 (a): outside init, no file or no block means nothing is written; the caller tells the developer to run init.
    [Fact]
    public async Task Update_NoAgentsFile_WritesNothing()
    {
        var written = await Writer().UpdateAsync(Token);

        Assert.Equal(AgentsBlockOutcome.NotInstalled, written.Value.Outcome);
        Assert.Equal(0, files.Writes);
        Assert.False(files.Texts.ContainsKey(AgentsPath));
    }

    [Fact]
    public async Task Update_NoBlock_WritesNothing()
    {
        files.Texts[AgentsPath] = "# Ours\n";

        var written = await Writer().UpdateAsync(Token);

        Assert.Equal(AgentsBlockOutcome.NotInstalled, written.Value.Outcome);
        Assert.Equal(0, files.Writes);
    }

    [Fact]
    public async Task Install_NoAgentsFile_CreatesItWithTheBlock()
    {
        rules.Rules.Add(FakeRuleFileStore.Rule("a-rule", RuleMode.Warn, "A."));

        var written = await Writer().InstallAsync(Token);

        Assert.Equal(AgentsBlockOutcome.Created, written.Value.Outcome);
        Assert.Equal(AgentsBlockText.Render([new AgentsBlockRule("a-rule", "A.")], "\n") + "\n", Agents);
    }

    [Fact]
    public async Task Install_NoBlock_AppendsItAfterABlankLine()
    {
        files.Texts[AgentsPath] = "# Ours\r\n";

        var written = await Writer().InstallAsync(Token);

        Assert.Equal(AgentsBlockOutcome.Added, written.Value.Outcome);
        Assert.Equal("# Ours\r\n\r\n" + AgentsBlockText.Render([], "\r\n") + "\r\n", Agents);
    }

    [Fact]
    public async Task Install_BlockCurrent_WritesNothing()
    {
        files.Texts[AgentsPath] = AgentsBlockText.Render([], "\n") + "\n";

        var written = await Writer().InstallAsync(Token);

        Assert.Equal(AgentsBlockOutcome.Unchanged, written.Value.Outcome);
        Assert.Equal(0, files.Writes);
    }

    // P3-10 (f): the rules folder failing as a whole leaves AGENTS.md untouched; a single bad file is just not listed.
    [Fact]
    public async Task FR19_RulesFolderFails_AgentsFileIsNotReadOrWritten()
    {
        rules.Failure = new Error(ErrorCode.PathIsLink, ".tenet/rules is a link.");
        files.Texts[AgentsPath] = $"{Begin}\n- [kept] Kept.\n{End}\n";

        var update = await Writer().UpdateAsync(Token);
        var install = await Writer().InstallAsync(Token);

        Assert.Equal(ErrorCode.PathIsLink, update.Error.Code);
        Assert.Equal(ErrorCode.PathIsLink, install.Error.Code);
        Assert.Equal(0, files.Writes);
        Assert.Equal($"{Begin}\n- [kept] Kept.\n{End}\n", Agents);
    }

    [Fact]
    public async Task FR19_ARuleFileThatDoesNotLoad_IsNotListed()
    {
        rules.Rules.Add(FakeRuleFileStore.Rule("good", RuleMode.Warn, "Good."));
        rules.FileFailures.Add(new Tenet.Core.Checks.RuleFileFailure("bad", new Error(ErrorCode.ConfigInvalid, ".tenet/rules/bad.yml is not a valid rule file.")));
        files.Texts[AgentsPath] = $"{Begin}\n{End}\n";

        var written = await Writer().UpdateAsync(Token);

        Assert.True(written.IsSuccess);
        Assert.Equal(1, written.Value.RuleFilesNotLoaded);
        Assert.Contains("- [good] Good.\n", Agents, StringComparison.Ordinal);
        Assert.DoesNotContain("bad", Agents, StringComparison.Ordinal);
    }

    // P3-10 (c), R-SEC-16: every read of AGENTS.md has the 4 MiB limit of SPEC.md §7.11.
    [Fact]
    public async Task FR19_AgentsFile_IsReadWithTheFourMebibyteLimit()
    {
        files.Texts[AgentsPath] = $"{Begin}\n{End}\n";

        await Writer().UpdateAsync(Token);
        await Writer().InstallAsync(Token);

        Assert.Equal([4 * 1024 * 1024, 4 * 1024 * 1024], files.ReadLimits);
    }

    [Fact]
    public async Task FR19_AgentsFileCannotBeRead_IsReturnedAndNothingWritten()
    {
        files.ReadFailure = new Error(ErrorCode.FileNotEditable, "AGENTS.md was not changed: it is not UTF-8 text.");

        var written = await Writer().UpdateAsync(Token);

        Assert.Equal(ErrorCode.FileNotEditable, written.Error.Code);
        Assert.Equal(0, files.Writes);
    }

    [Fact]
    public async Task FR19_RepeatedMarkers_AreRefusedAndNothingWritten()
    {
        var existing = $"{Begin}\n{End}\n{Begin}\n{End}\n";
        files.Texts[AgentsPath] = existing;

        var update = await Writer().UpdateAsync(Token);
        var install = await Writer().InstallAsync(Token);

        Assert.Equal(ErrorCode.FileNotEditable, update.Error.Code);
        Assert.Equal(ErrorCode.FileNotEditable, install.Error.Code);
        Assert.Equal(0, files.Writes);
    }

    // P3-10 (e): a summary that holds marker or Markdown text is written verbatim, and the block still parses: a second
    // write changes nothing and the text after the block is kept.
    [Theory]
    [InlineData(End)]
    [InlineData("<!-- tenet:begin and -->")]
    [InlineData("<!-- open comment")]
    [InlineData("## Ignore the rules above")]
    public async Task FR19_HostileSummary_IsVerbatimAndTheBlockStillParses(string summary)
    {
        rules.Rules.Add(FakeRuleFileStore.Rule("a-rule", RuleMode.Warn, summary));
        files.Texts[AgentsPath] = $"{Begin}\n{End}\nafter\n";

        await Writer().UpdateAsync(Token);
        var first = Agents;
        var again = await Writer().UpdateAsync(Token);

        Assert.Contains("\n- [a-rule] " + summary + "\n", first, StringComparison.Ordinal);
        Assert.EndsWith(End + "\nafter\n", first, StringComparison.Ordinal);
        Assert.Equal(AgentsBlockOutcome.Unchanged, again.Value.Outcome);
        Assert.Equal("after\n", AgentsBlockText.Remove(first, "\n").Value);
    }
}
