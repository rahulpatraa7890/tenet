using Tenet.Core.Hooks;
using Tenet.Core.Results;
using Tenet.Hooks.ClaudeCode;
using Tenet.Hooks.Git;

namespace Tenet.Hooks.Tests;

public sealed class HookAdapterRegistryTests
{
    private readonly ClaudeCodeHookAdapter claudeCode = new();
    private readonly GitHookAdapter git = new();

    [Fact]
    public void Find_ReturnsTheAdapterOfTheToolWord()
    {
        var registry = new HookAdapterRegistry([claudeCode, git]);

        Assert.Same(claudeCode, registry.Find(HookToolName.ClaudeCode).Value);
        Assert.Same(git, registry.Find(HookToolName.Git).Value);
    }

    [Theory]
    [InlineData("")]
    [InlineData("cursor")]
    [InlineData("Git")]
    [InlineData("claude_code")]
    public void Find_UnknownToolWord_IsAnExpectedFailure(string tool)
    {
        var result = new HookAdapterRegistry([claudeCode, git]).Find(tool);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.HookToolUnknown, result.Error.Code);
    }

    // The hook config is written by tenet init but lives in the repository; the error never repeats the word.
    [Fact]
    public void Find_UnknownToolWord_ErrorDoesNotRepeatIt()
    {
        var result = new HookAdapterRegistry([git]).Find("SECRET-MARKER");

        Assert.DoesNotContain("SECRET-MARKER", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Tools_AreTheToolWords_InTheOrderGiven()
    {
        Assert.Equal(["claude-code", "git"], new HookAdapterRegistry([claudeCode, git]).Tools);
    }

    // Two adapters for one tool is a wiring bug in the composition root.
    [Fact]
    public void TwoAdaptersForOneTool_AreRejected()
    {
        Assert.Throws<ArgumentException>(() => new HookAdapterRegistry([git, new GitHookAdapter()]));
    }
}
