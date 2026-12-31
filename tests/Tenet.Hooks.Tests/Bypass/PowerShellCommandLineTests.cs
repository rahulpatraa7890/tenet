using Tenet.Core.Hooks;
using Tenet.Hooks.Bypass;

namespace Tenet.Hooks.Tests.Bypass;

/// <summary>How the guard reads the text of Claude Code's PowerShell tool (SPEC.md §7.16, DECISIONS T4.7-3, T4.7-4).</summary>
public sealed class PowerShellCommandLineTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("git commit --no-verify -m x")]
    [InlineData("git add .; git commit -n -m x")]
    [InlineData("git add . && git commit -n -m x")]
    [InlineData("git add .\r\ngit commit -n -m x")]
    [InlineData("git commit -m x `\r\n  --no-verify")]
    [InlineData("git commit -m x `\n  --no-verify")]
    [InlineData("git commit --no`-verify -m x")]
    // A backslash is an ordinary character, also before a quote.
    [InlineData("git commit -m 'C:\\' -n")]
    [InlineData("git commit -m \"C:\\\" -n")]
    [InlineData("C:\\Git\\cmd\\git.exe commit -n")]
    [InlineData("& \"C:\\Program Files\\Git\\cmd\\git.exe\" commit --no-verify -m x")]
    [InlineData("&git commit -n")]
    // Quotes inside a string are doubled.
    [InlineData("git commit -m 'it''s' -n")]
    [InlineData("git commit -m \"a \"\"b\"\" c\" -n")]
    [InlineData("git commit \u201c-n\u201d -m x")]
    // Groups and blocks hold commands of their own, and the outer command goes on.
    [InlineData("git -C (git rev-parse --show-toplevel) commit -n")]
    [InlineData("git -C $(git rev-parse --show-toplevel) commit -n")]
    [InlineData("git commit -m \"on $(Get-Date -Format \"yyyy\")\" -n")]
    [InlineData("Write-Host \"$(git commit -n)\"")]
    [InlineData("if ($LASTEXITCODE -eq 0) { git commit -n -m x }")]
    [InlineData("if ($ok) { git status } else { git commit -n -m x }")]
    [InlineData("try { git commit -n } catch { }")]
    [InlineData("$files = @(git commit -n)")]
    [InlineData("return git commit -n")]
    [InlineData(". git commit -n")]
    [InlineData("git merge --no-verify feature")]
    [InlineData("$out = git commit -n -m x 2>&1")]
    [InlineData("$out=git commit -n")]
    [InlineData("[string]$out = git commit -n")]
    // Redirections.
    [InlineData("git commit -m x 2>&1 -n")]
    [InlineData("git commit -m x *>$null -n")]
    [InlineData("git commit -m x > out.txt -n")]
    // Here-strings and comments end where PowerShell ends them.
    [InlineData("git commit -m @'\nit's \"odd\n'@ -n")]
    [InlineData("git commit -m @\"\r\nan \" odd\r\n\"@ --no-verify")]
    [InlineData("$m = @'\nit's\n'@\ngit commit -n -m $m")]
    [InlineData("<# it's #> git commit -n")]
    [InlineData("# it's\ngit commit -n")]
    [InlineData("git --% commit -n")]
    // Wrappers.
    [InlineData("iex \"git commit -n\"")]
    [InlineData("Invoke-Expression -Command 'git commit -n'")]
    [InlineData("bash -c 'git commit -n'")]
    [InlineData("bash -c \"cd src`ngit commit -n\"")]
    [InlineData("cmd /c git commit -n")]
    [InlineData("pwsh -NoProfile -Command { git commit -n }")]
    [InlineData("pwsh -Command \"git commit -m 'C:\\' -n\"")]
    [InlineData("powershell -enc ZwBpAHQA")]
    [InlineData("git -c core.hooksPath=NUL commit -m x")]
    [InlineData("git config core.hooksPath NUL")]
    public void FR21_ACommandThatSkipsHooks_IsFound(string command) => Assert.True(IsIn(command));

    [Theory]
    [InlineData("")]
    [InlineData("git commit -m x")]
    [InlineData("git commit -m \"use `\"head -n 5`\" here\"")]
    [InlineData("git commit -m \"use \"\"head -n 5\"\" here\"")]
    [InlineData("git commit -m 'it''s -n here'")]
    [InlineData("git commit -m \"it\u2019s -n here\"")]
    [InlineData("git commit -m @'\nuse \"head -n 5\", it's\ngit commit -n\n'@")]
    [InlineData("git commit -m @\"\nuse \"head -n 5\"\n\"@")]
    [InlineData("Set-Content x.md @'\ngit commit -n\n'@")]
    [InlineData("git commit -m $(Get-Content -n 1 a.txt)")]
    [InlineData("git commit -m (Get-Content a.txt | head -n 1)")]
    [InlineData("git commit -m x > -n")]
    [InlineData("git commit -m x # -n")]
    [InlineData("<# git commit -n #> git status")]
    [InlineData("Write-Host 'git commit -n'")]
    [InlineData("git log -n 3")]
    [InlineData("return git log -n 3")]
    [InlineData(". ./build.ps1 -n")]
    [InlineData("git push -n")]
    [InlineData("robocopy src dst /E")]
    [InlineData("powershell -Command robocopy src dst /E")]
    [InlineData("cmd /c git commit -m \"do not use -n here\"")]
    [InlineData("git config core.hooksPath")]
    [InlineData("git commit -m ${env:MSG}")]
    public void FR21_ACommandThatKeepsHooks_IsNotFound(string command) => Assert.False(IsIn(command));

    [Theory]
    [InlineData(16, false)]
    [InlineData(17, true)]
    [InlineData(200_000, true)]
    public void FR21_GroupsNestedTooDeep_AreFound(int depth, bool expected) =>
        Assert.Equal(expected, IsIn(new string('(', depth) + "echo a" + new string(')', depth)));

    [Theory]
    [InlineData("\"")]
    [InlineData("'")]
    [InlineData("`")]
    [InlineData("git commit -n `")]
    [InlineData("@'")]
    [InlineData("@'\n")]
    [InlineData("${")]
    [InlineData("<#")]
    [InlineData(")}{(")]
    [InlineData("2>&")]
    public void FR21_MalformedText_IsReadWithoutFailing(string command) =>
        Assert.Equal(command.StartsWith("git", StringComparison.Ordinal), IsIn(command));

    [Theory]
    [InlineData("@' ")]
    [InlineData("@'\n")]
    [InlineData("<# ")]
    [InlineData("${a")]
    [InlineData("\"\"")]
    [InlineData("$x=")]
    [InlineData("{}")]
    public void FR21_HostileRepetition_IsReadInOnePass(string part)
    {
        var failure = Record.Exception(() => IsIn(string.Concat(Enumerable.Repeat(part, 200_000))));

        Assert.Null(failure);
    }

    private static bool IsIn(string command) => HookSkippingCommand.IsIn(command, ShellSyntax.PowerShell, Token);
}
