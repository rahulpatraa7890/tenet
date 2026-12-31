using Tenet.Core.Domain;
using Tenet.Core.Hooks;
using Tenet.Hooks.Bypass;

namespace Tenet.Hooks.Tests.Bypass;

/// <summary>The bypass guard of the pre-tool-use hook (SPEC.md §7.16, FR-21).</summary>
public sealed class BypassGuardTests
{
    private const string Denial = "tenet: do not skip hooks. Fix the reported violations, or ask the developer.";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void FR21_TheDenialMessage_IsTheOneInTheSpec() => Assert.Equal(Denial, BypassGuard.Message);

    [Theory]
    [InlineData("git commit --no-verify -m test")]
    [InlineData("git commit -n -m test")]
    [InlineData("git push --no-verify")]
    // DECISIONS W4-d: the agent may not set TENET_BYPASS itself.
    [InlineData("TENET_BYPASS=1 git commit -m test")]
    [InlineData("export TENET_BYPASS=x")]
    // DECISIONS T4.7-1, T4.7-5: hook skipping without --no-verify.
    [InlineData("bash -c \"git commit -n -m test\"")]
    [InlineData("git -c core.hooksPath=/dev/null commit -m test")]
    [InlineData("GIT_CONFIG_COUNT=1 GIT_CONFIG_KEY_0=core.hooksPath GIT_CONFIG_VALUE_0= git commit -m test")]
    [InlineData("HUSKY=0 git commit -m test")]
    [InlineData("LEFTHOOK=0 git commit -m test")]
    [InlineData("git config core.hooksPath /dev/null")]
    // DECISIONS T4.7-7.
    [InlineData("LEFTHOOK=false git commit -m test")]
    [InlineData("git config --unset core.hooksPath")]
    [InlineData("git merge --no-verify feature")]
    [InlineData("git rebase --no-verify main")]
    [InlineData("git am --no-verify fix.patch")]
    // Both reasons: skipping hooks is the one named.
    [InlineData("git commit -n -m test && tenet fix")]
    [InlineData("TENET_BYPASS=1 tenet fix")]
    public async Task FR21_ACommandThatSkipsHooks_IsDenied_WithTheSpecMessage(string command)
    {
        var response = await new BypassGuard(enabled: true).RunAsync(Request(command), Token);

        Assert.True(response.IsSuccess);
        Assert.Equal(Denial, response.Value.DenyReason);
        Assert.Null(response.Value.ViolationMessage);
    }

    // DECISIONS T4.7-6: a developer-only verb has its own message.
    [Theory]
    [InlineData("tenet wrong 3 --reason mismatch")]
    [InlineData("tenet rule mode no-console off")]
    [InlineData("tenet review")]
    [InlineData("tenet fix")]
    [InlineData("git commit -m \"tenet fix notes\"")]
    public async Task FR21_ADeveloperOnlyVerb_IsDenied_WithItsOwnMessage(string command)
    {
        var response = await new BypassGuard(enabled: true).RunAsync(Request(command), Token);

        Assert.Equal("tenet: only the developer runs this command. Ask them.", response.Value.DenyReason);
    }

    // DECISIONS T4.7-3: the text is read by the rules of the shell that runs it.
    [Fact]
    public async Task FR21_ThePowerShellCommand_IsReadAsPowerShell()
    {
        const string Command = "git commit -m \"say `\"head -n 5`\" twice\"";

        var powerShell = await new BypassGuard(enabled: true).RunAsync(Request(Command) with { ShellSyntax = ShellSyntax.PowerShell }, Token);
        var skipping = await new BypassGuard(enabled: true).RunAsync(Request("git commit -m \"C:\\\" -n") with { ShellSyntax = ShellSyntax.PowerShell }, Token);

        Assert.Same(HookResponse.Nothing, powerShell.Value);
        Assert.Equal(Denial, skipping.Value.DenyReason);
    }

    [Theory]
    [InlineData("git commit -m test")]
    [InlineData("git push -n")]
    [InlineData("npm test")]
    [InlineData("tenet check --staged")]
    [InlineData("bash -c 'git commit -m test'")]
    public async Task FR21_ACommandThatKeepsHooks_IsLeftAlone(string command)
    {
        var response = await new BypassGuard(enabled: true).RunAsync(Request(command), Token);

        Assert.Same(HookResponse.Nothing, response.Value);
    }

    // SPEC.md §7.16: the guard acts only "when hooks.bypass_guard is on".
    [Fact]
    public async Task FR21_WhenTheGuardIsOff_NothingIsDenied()
    {
        var response = await new BypassGuard(enabled: false).RunAsync(Request("git commit --no-verify -m test"), Token);

        Assert.Same(HookResponse.Nothing, response.Value);
        Assert.Same(HookResponse.Nothing, (await new BypassGuard(enabled: false).RunAsync(Request("TENET_BYPASS=1 git commit -m test"), Token)).Value);
    }

    // A tool call that is not a shell command (an edit, or a payload without a command) has nothing to guard.
    [Fact]
    public async Task FR21_ARequestWithoutAShellCommand_IsLeftAlone()
    {
        var withoutCommand = new AgentHookRequest(HookEvent.PreToolUse, Path.GetTempPath(), AiTool.ClaudeCode, "s-1", null, null);
        var gitRequest = new GitHookRequest(HookEvent.PreCommit, Path.GetTempPath());

        Assert.Same(HookResponse.Nothing, (await new BypassGuard(enabled: true).RunAsync(withoutCommand, Token)).Value);
        Assert.Same(HookResponse.Nothing, (await new BypassGuard(enabled: true).RunAsync(gitRequest, Token)).Value);
    }

    private static AgentHookRequest Request(string command) =>
        new(HookEvent.PreToolUse, Path.GetTempPath(), AiTool.ClaudeCode, "s-1", null, null) { ShellCommand = command };
}
