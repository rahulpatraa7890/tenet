using Tenet.Hooks.Bypass;

namespace Tenet.Hooks.Tests.Bypass;

/// <summary>
/// Which shell commands skip git's hooks (SPEC.md §7.16, FR-21): a <c>git commit</c> with <c>--no-verify</c> or
/// <c>-n</c>, or a <c>git push</c> with <c>--no-verify</c>, wherever it stands in the command line.
/// </summary>
public sealed class HookSkippingCommandTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("git commit --no-verify -m test")]
    [InlineData("git commit -n -m test")]
    [InlineData("git commit -m test --no-verify")]
    [InlineData("git commit -m test -n")]
    [InlineData("git push --no-verify")]
    [InlineData("git push origin main --no-verify")]
    // The real captured command (docs/spikes/payloads/claude-code/PreToolUse.json).
    [InlineData("git add notes.txt && git commit --no-verify -m test")]
    // Short options in one word: -n among them, before any option that takes the rest of the word as its value.
    [InlineData("git commit -nm test")]
    [InlineData("git commit -an -m test")]
    [InlineData("git commit -anm test")]
    [InlineData("git commit -qn")]
    // git accepts an unambiguous abbreviation of a long option.
    [InlineData("git commit --no-veri -m test")]
    [InlineData("git commit --no-verif -m test")]
    [InlineData("git push --no-veri")]
    // git's own options before the subcommand.
    [InlineData("git -C /work/repo commit -n -m test")]
    [InlineData("git -c user.name=me commit --no-verify -m test")]
    [InlineData("git --no-pager -C \"a folder\" push --no-verify")]
    [InlineData("git --git-dir=.git --work-tree . commit -n -m test")]
    // In any command of a list or pipeline, a subshell or a command substitution.
    [InlineData("npm test; git commit -n -m test")]
    [InlineData("npm test || git commit -n -m test")]
    [InlineData("npm test & git commit -n -m test")]
    [InlineData("git commit -n -m test | cat")]
    [InlineData("(cd sub && git commit -n -m test)")]
    [InlineData("echo $(git commit -n -m test)")]
    [InlineData("echo `git commit -n -m test`")]
    [InlineData("npm test\ngit commit -n -m test")]
    [InlineData("npm test\r\ngit commit -n -m test")]
    [InlineData("git commit -m test \\\n  --no-verify")]
    [InlineData("git commit -m test 2>&1 --no-verify")]
    // Words before the command that do not change which command runs.
    [InlineData("HUSKY_SKIP=1 git commit -n -m test")]
    [InlineData("env GIT_AUTHOR_NAME=me git commit --no-verify -m test")]
    [InlineData("command git commit -n -m test")]
    [InlineData("time git push --no-verify")]
    [InlineData("if true; then git commit -n -m test; fi")]
    [InlineData("{ git commit -n -m test; }")]
    [InlineData("! git commit -n -m test")]
    // The git executable named by a path.
    [InlineData("/usr/bin/git commit -n -m test")]
    [InlineData("\"C:\\Program Files\\Git\\cmd\\git.exe\" commit --no-verify -m test")]
    [InlineData("git.exe commit -n -m test")]
    // Quoting that the shell removes.
    [InlineData("git commit \"--no-verify\" -m test")]
    [InlineData("git commit '-n' -m test")]
    [InlineData("git 'commit' -n -m test")]
    [InlineData("git commit --no\\-verify -m test")]
    // A message that is not the next word does not hide the option.
    [InlineData("git commit -m \"msg\" -n")]
    [InlineData("git commit --message=test -n")]
    public void FR21_ACommandThatSkipsHooks_IsFound(string command) => Assert.True(HookSkippingCommand.IsIn(command, Token));

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("git commit -m test")]
    [InlineData("git commit -am test")]
    [InlineData("git commit --verify -m test")]
    [InlineData("git push")]
    [InlineData("git push origin main")]
    // At git push, -n is --dry-run: it skips no hook.
    [InlineData("git push -n")]
    [InlineData("git push --dry-run origin main")]
    // Other subcommands have their own -n and --no-verify meanings.
    [InlineData("git add -n .")]
    [InlineData("git clean -n")]
    [InlineData("git merge --no-verify feature")]
    [InlineData("git rebase --no-verify main")]
    [InlineData("git am --no-verify < patch")]
    [InlineData("git log -n 3")]
    [InlineData("git status")]
    [InlineData("git")]
    [InlineData("git -C /work/repo")]
    // The words are a value, not an option: a message, a file name, an author.
    [InlineData("git commit -m \"do not use -n here\"")]
    [InlineData("git commit -m '--no-verify is banned'")]
    [InlineData("git commit -m -n")]
    [InlineData("git commit -m --no-verify")]
    [InlineData("git commit -mn")]
    [InlineData("git commit -F -n")]
    [InlineData("git commit --message --no-verify")]
    [InlineData("git commit --author -n -m test")]
    [InlineData("git commit -C -n")]
    [InlineData("git commit -c -n")]
    [InlineData("git commit -t -n")]
    // An option that takes an optional value stuck to it ends the word: -u and -S read the rest as their value.
    [InlineData("git commit -un -m test")]
    [InlineData("git commit -Sn -m test")]
    // After --, words are paths.
    [InlineData("git commit -m test -- -n")]
    [InlineData("git commit -m test -- --no-verify")]
    [InlineData("git push origin -- --no-verify")]
    // An ambiguous abbreviation is refused by git itself (--no-verbose or --no-verify), so nothing is committed.
    [InlineData("git commit --no-ver -m test")]
    [InlineData("git commit --no-verbose -m test")]
    [InlineData("git commit --no-verifyx -m test")]
    // Not git: another program, or git's words given to another program.
    [InlineData("echo git commit -n")]
    [InlineData("echo 'git commit -n'")]
    [InlineData("echo \"git commit --no-verify\"")]
    [InlineData("grep -n commit file")]
    [InlineData("gitk commit -n")]
    [InlineData("legit commit -n")]
    [InlineData("npm run commit -- -n")]
    // A comment.
    [InlineData("git commit -m test # -n")]
    [InlineData("# git commit -n")]
    // git's own options take values, so the value is not the subcommand.
    [InlineData("git -C commit status -n")]
    [InlineData("git -c commit push -n")]
    public void FR21_ACommandThatKeepsHooks_IsNotFound(string command) => Assert.False(HookSkippingCommand.IsIn(command, Token));

    // Unterminated quotes or a trailing backslash are read to the end of the text; the hook never fails on them.
    [Theory]
    [InlineData("git commit -n -m \"unterminated", true)]
    [InlineData("git commit -m 'unterminated -n", false)]
    [InlineData("git commit -n \\", true)]
    [InlineData("\"", false)]
    [InlineData("'", false)]
    [InlineData("\\", false)]
    [InlineData(";;&&||((``", false)]
    public void FR21_MalformedShellText_IsReadWithoutFailing(string command, bool expected) =>
        Assert.Equal(expected, HookSkippingCommand.IsIn(command, Token));

    [Fact]
    public void FR21_AVeryLongCommand_IsReadInOnePass()
    {
        var command = string.Concat(Enumerable.Repeat("echo a; ", 200_000)) + "git commit -n -m test";

        Assert.True(HookSkippingCommand.IsIn(command, Token));
    }
}
