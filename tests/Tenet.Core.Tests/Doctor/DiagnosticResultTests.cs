using Tenet.Core.Doctor;

namespace Tenet.Core.Tests.Doctor;

// SPEC.md §7.14: each doctor check gives ok, warn or fail with a one-line fix hint.
public sealed class DiagnosticResultTests
{
    [Fact]
    public void FR20_Combine_TakesTheWorstStatus_AndJoinsMessagesAndHints()
    {
        var combined = DiagnosticResult.Combine(
        [
            DiagnosticResult.Ok("a is fine."),
            DiagnosticResult.Warn("b is odd.", "Look at b."),
            DiagnosticResult.Fail("c is broken.", "Fix c."),
        ]);

        Assert.Equal(DiagnosticStatus.Fail, combined.Status);
        Assert.Equal("b is odd. c is broken.", combined.Message);
        Assert.Equal("Look at b. Fix c.", combined.FixHint);
    }

    [Fact]
    public void FR20_Combine_OfOnlyOk_KeepsEveryMessageAndHasNoHint()
    {
        var combined = DiagnosticResult.Combine([DiagnosticResult.Ok("a is fine."), DiagnosticResult.Ok("b is fine.")]);

        Assert.Equal(DiagnosticStatus.Ok, combined.Status);
        Assert.Equal("a is fine. b is fine.", combined.Message);
        Assert.Null(combined.FixHint);
    }

    // When something is wrong, the parts that are fine are left out, so the one line shows the problem.
    [Fact]
    public void FR20_Combine_WithAProblem_LeavesOutWhatIsFine()
    {
        var combined = DiagnosticResult.Combine([DiagnosticResult.Ok("a is fine."), DiagnosticResult.Warn("b is odd.", "Look at b.")]);

        Assert.Equal("b is odd.", combined.Message);
    }

    [Fact]
    public void FR20_TheSameHintTwice_IsShownOnce()
    {
        var combined = DiagnosticResult.Combine([DiagnosticResult.Fail("a is broken.", "Run x."), DiagnosticResult.Fail("b is broken.", "Run x.")]);

        Assert.Equal("Run x.", combined.FixHint);
    }

    [Fact]
    public void FR20_AProblem_NeedsAFixHint()
    {
        Assert.Throws<ArgumentException>(() => DiagnosticResult.Fail("broken.", " "));
        Assert.Throws<ArgumentException>(() => DiagnosticResult.Warn("odd.", ""));
    }
}
