using Tenet.Core.Hooks;
using Tenet.Hooks.Bypass;

namespace Tenet.Hooks.Tests.Bypass;

/// <summary>
/// Which shell commands skip git's hooks (SPEC.md §7.16, FR-21): a <c>git commit</c> with <c>--no-verify</c> or
/// <c>-n</c>, or a <c>git push</c>, <c>merge</c>, <c>rebase</c> or <c>am</c> with <c>--no-verify</c>, wherever it stands in
/// the command line.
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
    [InlineData("coproc git commit -n -m test")]
    [InlineData("builtin command git commit -n -m test")]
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
    public void FR21_ACommandThatSkipsHooks_IsFound(string command) => Assert.True(HookSkippingCommand.IsIn(command, ShellSyntax.Posix, Token));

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
    // Other subcommands have their own meaning of -n.
    [InlineData("git add -n .")]
    [InlineData("git clean -n")]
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
    public void FR21_ACommandThatKeepsHooks_IsNotFound(string command) => Assert.False(HookSkippingCommand.IsIn(command, ShellSyntax.Posix, Token));

    // DECISIONS T4.7-7: --no-verify skips pre-merge-commit and commit-msg at merge, pre-rebase at rebase, and
    // applypatch-msg and pre-applypatch at am, whose -n is its short form. Abbreviations as git 2.54 accepts them.
    [Theory]
    [InlineData("git merge --no-verify feature")]
    [InlineData("git merge feature --no-verify")]
    [InlineData("git merge -m \"a message\" --no-verify feature")]
    [InlineData("git merge -n --no-verify feature")]
    [InlineData("git rebase --no-verify main")]
    [InlineData("git rebase --no-veri main")]
    [InlineData("git rebase -i --onto main --no-verify topic")]
    [InlineData("git am --no-verify < patch")]
    [InlineData("git am -n fix.patch")]
    [InlineData("git am -3n fix.patch")]
    [InlineData("git am --no-v fix.patch")]
    [InlineData("git am -p 1 --no-ver fix.patch")]
    [InlineData("git -C repo merge --no-verify feature")]
    [InlineData("bash -c 'git rebase --no-verify main'")]
    public void FR21_AMergeRebaseOrAmThatSkipsHooks_IsFound(string command) =>
        Assert.True(HookSkippingCommand.IsIn(command, ShellSyntax.Posix, Token));

    [Theory]
    [InlineData("git merge feature")]
    [InlineData("git rebase main")]
    [InlineData("git am fix.patch")]
    // At merge and rebase, -n is --no-stat.
    [InlineData("git merge -n feature")]
    [InlineData("git rebase -n main")]
    [InlineData("git merge --no-verify-signatures feature")]
    [InlineData("git merge --verify feature")]
    // git refuses these as ambiguous (--no-verbose, --no-verify-signatures), so nothing happens.
    [InlineData("git merge --no-verif feature")]
    [InlineData("git rebase --no-ver main")]
    // The words are the value of another option, or come after --.
    [InlineData("git merge -m --no-verify feature")]
    [InlineData("git merge --into-name --no-verify feature")]
    [InlineData("git rebase -x --no-verify main")]
    [InlineData("git rebase --exec --no-verify main")]
    [InlineData("git am --directory -n fix.patch")]
    [InlineData("git am -Sn fix.patch")]
    [InlineData("git am -- -n")]
    [InlineData("git merge --abort")]
    [InlineData("git rebase --continue")]
    public void FR21_AMergeRebaseOrAmThatKeepsHooks_IsNotFound(string command) =>
        Assert.False(HookSkippingCommand.IsIn(command, ShellSyntax.Posix, Token));

    // DECISIONS T4.7-1: git's own option -c or --config-env setting core.hooksPath skips the hooks, whatever the
    // subcommand.
    [Theory]
    [InlineData("git -c core.hooksPath=/dev/null commit -m test")]
    [InlineData("git -c core.hooksPath= commit -m test")]
    [InlineData("git -c core.hooksPath commit -m test")]
    [InlineData("git -c CORE.HOOKSPATH=x commit -m test")]
    [InlineData("git -c 'core.hooksPath=/dev/null' push")]
    [InlineData("git -C repo -c user.name=me -c core.hooksPath=/dev/null merge feature")]
    [InlineData("git --config-env=core.hooksPath=EMPTY commit -m test")]
    [InlineData("git --config-env core.hooksPath=EMPTY commit -m test")]
    [InlineData("npm test && git -c core.hooksPath=/dev/null commit -m test")]
    [InlineData("git -c core.hooksPath=/dev/null")]
    public void FR21_GitConfigSettingHooksPath_IsFound(string command) => Assert.True(HookSkippingCommand.IsIn(command, ShellSyntax.Posix, Token));

    [Theory]
    [InlineData("git -c core.editor=vim commit -m test")]
    [InlineData("git -c core.hooksPathx=1 commit -m test")]
    [InlineData("git -c user.name=core.hooksPath commit -m test")]
    [InlineData("git --config-env=user.name=NAME commit -m test")]
    // After the subcommand -c is not git's option, and reading the setting is not setting it.
    [InlineData("git commit -c core.hooksPath=x")]
    [InlineData("git config --get core.hooksPath")]
    [InlineData("echo git -c core.hooksPath=/dev/null commit")]
    public void FR21_GitConfigNotSettingHooksPath_IsNotFound(string command) => Assert.False(HookSkippingCommand.IsIn(command, ShellSyntax.Posix, Token));

    // DECISIONS T4.7-1: a shell wrapper's arguments are read again, each as a command line, and from the first one
    // that is not an option as one command.
    [Theory]
    [InlineData("bash -c \"git commit -n -m test\"")]
    [InlineData("sh -c 'git push --no-verify'")]
    [InlineData("bash -lc 'git commit --no-verify -m test'")]
    [InlineData("bash -o pipefail -c 'npm test && git commit -n -m test'")]
    [InlineData("zsh -c 'git commit -n'")]
    [InlineData("dash -c 'git commit -n'")]
    [InlineData("ksh -c 'git commit -n'")]
    [InlineData("mksh -c 'git commit -n'")]
    [InlineData("ash -c 'git commit -n'")]
    [InlineData("fish -c 'git commit -n'")]
    [InlineData("/bin/bash -c 'git commit -n'")]
    [InlineData("BASH.EXE -c 'git commit -n'")]
    [InlineData("\"C:\\Program Files\\Git\\bin\\bash.exe\" -c 'git commit -n'")]
    [InlineData("cmd /c git commit -n -m test")]
    [InlineData("cmd.exe /C \"git commit --no-verify -m test\"")]
    [InlineData("pwsh -Command \"git commit -n -m test\"")]
    [InlineData("powershell -c 'git push --no-verify'")]
    [InlineData("powershell.exe -NoProfile -Command git commit -n")]
    [InlineData("eval \"git commit -n -m test\"")]
    [InlineData("eval git commit -n -m test")]
    [InlineData("eval 'git commit' '-n'")]
    [InlineData("npm test && bash -c 'git commit -n'")]
    [InlineData("env FOO=1 bash -c 'git commit -n'")]
    [InlineData("bash -c 'git -c core.hooksPath=/dev/null commit -m test'")]
    [InlineData("bash -c \"sh -c 'git commit -n'\"")]
    // Nested wrappers up to four deep are read.
    [InlineData("bash -c \"bash -c 'bash -c \\\"bash -c git\\\\ commit\\\\ -n\\\"'\"")]
    // Forms that cannot be read reliably are denied: PowerShell's encoded command.
    [InlineData("pwsh -EncodedCommand ZwBpAHQAIABzAHQAYQB0AHUAcwA=")]
    [InlineData("powershell -enc ZwBpAHQA")]
    [InlineData("powershell -e ZwBpAHQA")]
    [InlineData("pwsh -ec ZwBpAHQA")]
    [InlineData("powershell /EncodedCommand ZwBpAHQA")]
    [InlineData("pwsh -NoProfile -ENCODED ZwBpAHQA")]
    public void FR21_AWrappedCommandThatSkipsHooks_IsFound(string command) => Assert.True(HookSkippingCommand.IsIn(command, ShellSyntax.Posix, Token));

    [Theory]
    [InlineData("bash -c 'git commit -m test'")]
    [InlineData("sh -c 'npm test'")]
    [InlineData("bash script.sh")]
    [InlineData("bash script.sh -n")]
    [InlineData("cmd /c git commit -m test")]
    [InlineData("pwsh -Command Get-ChildItem")]
    [InlineData("pwsh -ExecutionPolicy Bypass -File build.ps1")]
    [InlineData("pwsh -NoProfile -Command \"git status\"")]
    [InlineData("eval \"git push -n\"")]
    [InlineData("bash -c 'echo \"git commit -n\"'")]
    [InlineData("echo bash -c 'git commit -n'")]
    [InlineData("bashful -c 'git commit -n'")]
    public void FR21_AWrappedCommandThatKeepsHooks_IsNotFound(string command) => Assert.False(HookSkippingCommand.IsIn(command, ShellSyntax.Posix, Token));

    // A wrapper nested more than four deep cannot be read within the limit, so it is denied (SPEC.md §7.16).
    [Fact]
    public void FR21_AWrapperNestedMoreThanFourDeep_IsFound()
    {
        Assert.False(HookSkippingCommand.IsIn(Nested(4, "git status"), ShellSyntax.Posix, Token));
        Assert.True(HookSkippingCommand.IsIn(Nested(4, "git commit -n"), ShellSyntax.Posix, Token));
        Assert.True(HookSkippingCommand.IsIn(Nested(5, "git status"), ShellSyntax.Posix, Token));
    }

    // DECISIONS T4.7-4: PowerShell's options are read only up to -Command, -File or the first plain argument.
    [Theory]
    [InlineData("powershell -Command robocopy src dst /E")]
    [InlineData("pwsh -File deploy.ps1 -e prod")]
    [InlineData("pwsh -NoProfile -ExecutionPolicy Bypass -File deploy.ps1 -enc prod")]
    [InlineData("pwsh deploy.ps1 -e prod")]
    [InlineData("pwsh -c npm run build -e prod")]
    public void FR21_AnOptionOfTheProgramPowerShellRuns_IsNotPowerShellsOwn(string command) =>
        Assert.False(HookSkippingCommand.IsIn(command, ShellSyntax.Posix, Token));

    [Theory]
    [InlineData("powershell -ExecutionPolicy Bypass -enc ZwBpAHQA")]
    [InlineData("powershell -ep Bypass -NoProfile -e ZwBpAHQA")]
    [InlineData("pwsh -WorkingDirectory src -EncodedCommand ZwBpAHQA")]
    [InlineData("pwsh -w hidden -Command git commit -n")]
    public void FR21_PowerShellsOptionsAfterAnOptionWithAValue_AreRead(string command) =>
        Assert.True(HookSkippingCommand.IsIn(command, ShellSyntax.Posix, Token));

    // DECISIONS T4.7-4: cmd /c keeps its arguments apart, so a quoted message is still one value.
    [Theory]
    [InlineData("cmd /c git commit -m \"do not use -n here\"", false)]
    [InlineData("cmd /c git commit -m \"it's; git commit -n\"", false)]
    [InlineData("cmd /c git commit -m \"do not\" -n", true)]
    [InlineData("cmd /c \"C:/Program Files/Git/cmd/git.exe\" commit -n", true)]
    [InlineData("cmd //c \"cd src && git commit -n\"", true)]
    [InlineData("cmd /c \"git commit\" -n", true)]
    public void FR21_TheArgumentsOfCmd_KeepTheirQuotes(string command, bool expected) =>
        Assert.Equal(expected, HookSkippingCommand.IsIn(command, ShellSyntax.Posix, Token));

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
        Assert.Equal(expected, HookSkippingCommand.IsIn(command, ShellSyntax.Posix, Token));

    [Fact]
    public void FR21_AVeryLongCommand_IsReadInOnePass()
    {
        var command = string.Concat(Enumerable.Repeat("echo a; ", 200_000)) + "git commit -n -m test";

        Assert.True(HookSkippingCommand.IsIn(command, ShellSyntax.Posix, Token));
    }

    // A long line of wrappers side by side is still read in one bounded pass.
    [Fact]
    public void FR21_ManyWrappersInOneLine_AreRead()
    {
        var command = string.Concat(Enumerable.Repeat("bash -c 'echo a'; ", 50_000)) + "bash -c 'git commit -n'";

        Assert.True(HookSkippingCommand.IsIn(command, ShellSyntax.Posix, Token));
    }

    // `inner` run through `depth` nested `bash -c '…'` wrappers, quoted as a POSIX shell reads them.
    private static string Nested(int depth, string inner)
    {
        var command = inner;
        for (var i = 0; i < depth; i++)
        {
            command = "bash -c '" + command.Replace("'", "'\\''", StringComparison.Ordinal) + "'";
        }

        return command;
    }
}
