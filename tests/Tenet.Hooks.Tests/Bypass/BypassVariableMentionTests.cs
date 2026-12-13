using Tenet.Hooks.Bypass;

namespace Tenet.Hooks.Tests.Bypass;

/// <summary>
/// A shell command in which the agent sets <c>TENET_BYPASS</c> itself (SPEC.md §7.16, DECISIONS W4-d): any mention of the
/// name, once quotes, backslashes, PowerShell backticks and escaped line ends are removed, in any letter case.
/// </summary>
public sealed class BypassVariableMentionTests
{
    [Theory]
    [InlineData("TENET_BYPASS=1 git commit -m test")]
    [InlineData("TENET_BYPASS=\"tests are flaky\" git commit -m test")]
    [InlineData("export TENET_BYPASS=x && git commit -m test")]
    [InlineData("env TENET_BYPASS=x git commit -m test")]
    [InlineData("set TENET_BYPASS=x")]
    [InlineData("set \"TENET_BYPASS=x\" && git commit -m test")]
    [InlineData("$env:TENET_BYPASS=\"x\"; git commit -m test")]
    [InlineData("$env:TENET_BYPASS = 'x'")]
    [InlineData("setx TENET_BYPASS x")]
    [InlineData("[Environment]::SetEnvironmentVariable('TENET_BYPASS', 'x')")]
    [InlineData("git add a && TENET_BYPASS=x git commit -m test")]
    // Any letter case: Windows environment names ignore it.
    [InlineData("tenet_bypass=1 git commit -m test")]
    [InlineData("$Env:Tenet_Bypass='x'")]
    // Quoting and escapes that the shell removes do not hide the name.
    [InlineData("TENET_\"BYPASS\"=1 git commit -m test")]
    [InlineData("'TENET_BYPASS'=1 git commit -m test")]
    [InlineData("TENET\\_BYPASS=1 git commit -m test")]
    [InlineData("TENET_BYP\\\nASS=1 git commit -m test")]
    [InlineData("TENET_BYP\\\r\nASS=1 git commit -m test")]
    [InlineData("$env:TENET_`BYPASS='x'")]
    // Ambiguous shapes are denied (owner, W4-d): reading or searching for the name too.
    [InlineData("echo $TENET_BYPASS")]
    [InlineData("grep -rn TENET_BYPASS src")]
    public void FR21_ACommandThatMentionsTenetBypass_IsFound(string command) =>
        Assert.True(BypassVariableMention.IsIn(command));

    [Theory]
    [InlineData("")]
    [InlineData("git commit -m test")]
    [InlineData("TENET_DEBUG=1 git commit -m test")]
    [InlineData("export BYPASS=1")]
    [InlineData("TENET_BYPAS=1 git commit -m test")]
    // A name built at run time is not found (SPEC.md §7.16).
    [InlineData("TENET_$X=1 git commit -m test")]
    public void FR21_ACommandWithoutTheName_IsNotFound(string command) =>
        Assert.False(BypassVariableMention.IsIn(command));
}
