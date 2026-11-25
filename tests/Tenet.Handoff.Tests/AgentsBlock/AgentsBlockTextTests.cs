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
}
