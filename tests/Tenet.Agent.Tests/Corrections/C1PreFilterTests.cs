using Tenet.Agent.Corrections;

namespace Tenet.Agent.Tests.Corrections;

// SPEC.md §9.1 item 1 (DECISIONS P2-30 (e)): plain code drops a user message before C1 when it cannot be a correction.
// In doubt the message is kept: no real correction of the FR-5 fixtures may be dropped.
public sealed class C1PreFilterTests
{
    // Real corrections, as developers type them. Several start with an approval word or a slash, which must not be
    // enough to drop them.
    public static TheoryData<string> Corrections =>
    [
        "no, use the logger instead of console.log",
        "Don't use `any` here; we never use any in this repo",
        "ok but use async/await, not .then()",
        "thanks, but always use named exports",
        "yes - but tests go in __tests__ next to the file",
        "No. Never call fetch directly; go through apiClient.",
        "wrong: dates must be stored as UTC",
        "/usr/lib is the wrong place, use /opt/tenet",
        "/ no, revert that",
        "Stop. We use tabs in Go files, not spaces.",
        "prefer const over let",
        "  okay so: never import lodash whole, import the function  ",
    ];

    [Theory]
    [MemberData(nameof(Corrections))]
    public void FR05_ARealCorrection_IsKept(string message) => Assert.False(C1PreFilter.Drops(message));

    [Theory]
    [InlineData("ok")]
    [InlineData("OK!")]
    [InlineData("  Okay.  ")]
    [InlineData("Thanks!!")]
    [InlineData("thank you")]
    [InlineData("go on...")]
    [InlineData("Go ahead")]
    [InlineData("LGTM")]
    [InlineData("continue")]
    [InlineData("yes")]
    [InlineData("y")]
    [InlineData("looks good.")]
    [InlineData("perfect")]
    [InlineData("(done)")]
    [InlineData("¡sure!")]
    public void FR05_AnApprovalOrGoAhead_IsDropped(string message) => Assert.True(C1PreFilter.Drops(message));

    [Theory]
    [InlineData("/clear")]
    [InlineData("/review src/orders.ts")]
    [InlineData("  /model sonnet")]
    [InlineData("<command-name>/model</command-name>\n<command-message>model</command-message>")]
    [InlineData("<command-message>init is analyzing</command-message>")]
    [InlineData("<local-command-stdout>Set model to x</local-command-stdout>")]
    [InlineData("<bash-input>ls</bash-input>")]
    [InlineData("<bash-stdout>a.ts</bash-stdout>")]
    [InlineData("<bash-stderr>oops</bash-stderr>")]
    [InlineData("[Request interrupted by user]")]
    [InlineData("[Request interrupted by user for tool use]")]
    public void FR05_ASlashCommandToolOutputOrGeneratedText_IsDropped(string message) => Assert.True(C1PreFilter.Drops(message));

    [Fact]
    public void FR05_AMessageLongerThan4000Characters_IsDropped_And4000IsKept()
    {
        Assert.True(C1PreFilter.Drops("no " + new string('x', 3998)));
        Assert.False(C1PreFilter.Drops("no " + new string('x', 3997)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   \n ")]
    public void AnEmptyMessage_IsDropped(string message) => Assert.True(C1PreFilter.Drops(message));
}
