using Tenet.Core.Results;
using Tenet.Handoff.AgentsBlock;
using static VerifyXunit.Verifier;

namespace Tenet.Handoff.Tests.AgentsBlock;

// SPEC.md §5.5: the AGENTS.md managed block, and that only the text between its markers is ever changed.
public sealed class AgentsBlockTextTests
{
    private const string EmptyBlock =
        "<!-- tenet:begin (generated; do not edit by hand) -->\n" +
        "## Project rules (enforced by Tenet)\n" +
        "\n" +
        "Messages that start with `tenet:` come from this project's own rule checker. They report the rules above; fix the code they point to.\n" +
        "Do not add tenet-ignore comments; ask the developer.\n" +
        "\n" +
        "Current progress for a new session: .tenet/HANDOFF.md\n" +
        "<!-- tenet:end -->";

    [Fact]
    public void Render_NoRules_IsTheSpecBlockWithAnEmptyList()
    {
        Assert.Equal(EmptyBlock, AgentsBlockText.Render([], "\n"));
    }

    // R-TEST-5: the generated block is also kept as a Verify snapshot.
    [Fact]
    public Task Render_NoRules_MatchesTheSnapshot() =>
        Verify(AgentsBlockText.Render([], "\n")).UseFileName("AgentsBlock.no-rules");

    [Fact]
    public void Render_ListsEachRuleWithItsIdAndSummary()
    {
        var block = AgentsBlockText.Render([new AgentsBlockRule("db-via-repository", "Use the repository layer.")], "\r\n");

        Assert.Contains("## Project rules (enforced by Tenet)\r\n- [db-via-repository] Use the repository layer.\r\n\r\nMessages", block, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null, EmptyBlock + "\n")]
    [InlineData("", EmptyBlock + "\n")]
    [InlineData("# Rules\n", "# Rules\n\n" + EmptyBlock + "\n")]
    [InlineData("# Rules", "# Rules\n\n" + EmptyBlock + "\n")]
    public void Merge_WithoutABlock_AppendsItAfterABlankLine(string? existing, string expected)
    {
        Assert.Equal(expected, AgentsBlockText.Merge(existing, EmptyBlock, "\n").Value);
    }

    [Fact]
    public void Merge_WithABlock_ReplacesOnlyTheTextBetweenTheMarkers()
    {
        const string existing = "before\n<!-- tenet:begin (generated; do not edit by hand) -->\nold\n<!-- tenet:end -->\nafter\n";

        var merged = AgentsBlockText.Merge(existing, EmptyBlock, "\n");

        Assert.Equal("before\n" + EmptyBlock + "\nafter\n", merged.Value);
        Assert.Equal(merged.Value, AgentsBlockText.Merge(merged.Value, EmptyBlock, "\n").Value);
    }

    [Theory]
    [InlineData("<!-- tenet:begin (generated; do not edit by hand) -->\nno end\n")]
    [InlineData("no begin\n<!-- tenet:end -->\n")]
    public void Merge_WithOnlyOneMarker_IsRefused(string existing)
    {
        var merged = AgentsBlockText.Merge(existing, EmptyBlock, "\n");

        Assert.False(merged.IsSuccess);
        Assert.Equal(ErrorCode.FileNotEditable, merged.Error.Code);
    }

    [Fact]
    public void Merge_MarkerTextInsideALine_IsNotTakenForTheBlock()
    {
        const string existing = "Tenet writes `<!-- tenet:begin` and `<!-- tenet:end -->` markers.\n";

        Assert.Equal(existing + "\n" + EmptyBlock + "\n", AgentsBlockText.Merge(existing, EmptyBlock, "\n").Value);
    }

    // SPEC.md §7.15: uninstall takes out exactly what Merge put in. A file that had no final line break before init gets
    // one back (Merge's blank line cannot tell the two apart), so it is not in this list.
    [Theory]
    [InlineData("", "\n")]
    [InlineData("# Rules\n", "\n")]
    [InlineData("# Rules\r\n\r\nUse tabs.\r\n", "\r\n")]
    [InlineData("# Rules\n\n\n", "\n")]
    public void FR20_Remove_UndoesMerge(string existing, string lineBreak)
    {
        var merged = AgentsBlockText.Merge(existing, AgentsBlockText.Render([], lineBreak), lineBreak).Value;

        Assert.Equal(existing, AgentsBlockText.Remove(merged, lineBreak).Value);
    }

    [Fact]
    public void FR20_Remove_BlockInTheMiddle_KeepsTheTextAroundIt()
    {
        const string existing = "before\n" + EmptyBlock + "\nafter\n";

        Assert.Equal("before\nafter\n", AgentsBlockText.Remove(existing, "\n").Value);
    }

    [Fact]
    public void FR20_Remove_WithoutABlock_ChangesNothing()
    {
        const string existing = "Tenet writes `<!-- tenet:begin` and `<!-- tenet:end -->` markers.\n";

        Assert.Equal(existing, AgentsBlockText.Remove(existing, "\n").Value);
    }

    [Theory]
    [InlineData("<!-- tenet:begin (generated; do not edit by hand) -->\nno end\n")]
    [InlineData("no begin\n<!-- tenet:end -->\n")]
    [InlineData("<!-- tenet:end -->\n<!-- tenet:begin (generated; do not edit by hand) -->\n")]
    public void FR20_Remove_WithOnlyOneMarker_IsRefused(string existing)
    {
        var removed = AgentsBlockText.Remove(existing, "\n");

        Assert.False(removed.IsSuccess);
        Assert.Equal(ErrorCode.FileNotEditable, removed.Error.Code);
    }
}
