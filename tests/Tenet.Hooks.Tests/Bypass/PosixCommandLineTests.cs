using Tenet.Core.Hooks;
using Tenet.Hooks.Bypass;

namespace Tenet.Hooks.Tests.Bypass;

/// <summary>
/// How the guard reads a POSIX command line (SPEC.md §7.16, DECISIONS T4.7-4, T4.7-5): command substitutions,
/// redirections, here-documents and <c>$'…'</c> neither hide an option nor turn text into one; and <c>git config</c>
/// writing or removing <c>core.hooksPath</c>.
/// </summary>
public sealed class PosixCommandLineTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("git -C $(git rev-parse --show-toplevel) commit -n -m x")]
    [InlineData("git -C \"$(git rev-parse --show-toplevel)\" commit -n -m x")]
    [InlineData("git -C `git rev-parse --show-toplevel` commit -n -m x")]
    [InlineData("git commit -m $(date +%F) --no-verify")]
    [InlineData("git commit -m `date +%F` --no-verify")]
    [InlineData("git commit -m \"on $(date \"+%F %T\")\" --no-verify")]
    [InlineData("git commit -m \"on `date \\\"+%F\\\"`\" --no-verify")]
    [InlineData("echo \"$(git commit -n)\"")]
    [InlineData("echo \"`git commit -n`\"")]
    [InlineData("echo \"$(echo \"$(git commit -n)\")\"")]
    [InlineData("echo `echo \\`git commit -n\\``")]
    [InlineData("echo $( (cd sub; git status) ; git commit -n)")]
    [InlineData("echo $((git commit -n) )")]
    [InlineData("echo $((1 + $(git commit -n)))")]
    [InlineData("diff <(git commit -n) a.txt")]
    [InlineData("git commit -F <(echo message) -n")]
    [InlineData("bash -c \"git -C $(git rev-parse --show-toplevel) commit -n\"")]
    [InlineData("bash -c 'git -C $(git rev-parse --show-toplevel) commit -n'")]
    public void FR21_ASubstitution_DoesNotHideAnOption(string command) => Assert.True(IsIn(command));

    [Theory]
    [InlineData("git commit -m $(head -n 1 notes.txt)")]
    [InlineData("git commit -m \"$(head -n 1 notes.txt)\"")]
    [InlineData("git commit -m \"$(git log -n 1 --format=%s)\"")]
    [InlineData("git commit -m `head -n 1 notes.txt`")]
    [InlineData("echo $(git commit -m x) -n")]
    [InlineData("git commit -m '$(git commit -n)'")]
    [InlineData("git commit -m \"\\$(git commit -n)\"")]
    public void FR21_AnOptionInsideASubstitution_BelongsToItsOwnCommand(string command) => Assert.False(IsIn(command));

    // DECISIONS T4.7-7: in $'…' a backslash escapes the quote, and the $ is not part of the word.
    [Theory]
    [InlineData("git commit -m $'it\\'s: use head -n 5'")]
    [InlineData("git commit -m $'fix: it\\'s \"odd\\n\\nuse -n'")]
    [InlineData("git commit -m $'a path C:\\\\' && head -n 5 a.txt")]
    [InlineData("git commit -m $'open -n")]
    [InlineData("git commit -m $'open -n\\")]
    [InlineData("git commit -m x --author=$'O\\'Neil -n <o@x>'")]
    // Not this quoting: inside double quotes, and after an escaped $.
    [InlineData("git commit -m \"cost $'it\\' -n\"")]
    [InlineData("echo \\$'a\\' && git commit -m 'b -n'")]
    public void FR21_AnsiCQuotedText_IsOneWord(string command) => Assert.False(IsIn(command));

    [Theory]
    [InlineData("git commit -m $'it\\'s' -n")]
    [InlineData("git commit -m $'a path C:\\\\' -n")]
    [InlineData("git commit $'-n' -m x")]
    [InlineData("git commit -m $'' -n")]
    [InlineData("bash -c $'echo it\\\\\\'s\\ngit commit -n'")]
    [InlineData("cat <<$'EOF'\nit's\nEOF\ngit commit -n")]
    [InlineData("echo \"$(git commit -m $'it\\'s' -n)\"")]
    public void FR21_AnsiCQuotedText_DoesNotHideAnOption(string command) => Assert.True(IsIn(command));

    [Theory]
    [InlineData("git commit -m x &>/dev/null --no-verify")]
    [InlineData("git commit -m x &>> log.txt --no-verify")]
    [InlineData("git commit -m x >& log.txt --no-verify")]
    [InlineData("git commit -m x > log.txt -n")]
    [InlineData("git commit -m x >log.txt 2>&1 -n")]
    [InlineData("git commit -m x >| log.txt -n")]
    [InlineData("git commit -m x 2>&- -n")]
    [InlineData("git commit -F - <message.txt -n")]
    [InlineData("2>/dev/null git commit -n -m x")]
    [InlineData("> log.txt git commit -n -m x")]
    [InlineData("< in.txt 2> \"a file\" git commit -n -m x")]
    [InlineData("{fd}>log.txt git commit -n -m x")]
    [InlineData("git >log.txt commit -n")]
    [InlineData("echo 'to <me>'|git commit -n -F -")]
    public void FR21_ARedirection_DoesNotHideAnOption(string command) => Assert.True(IsIn(command));

    [Theory]
    [InlineData("git commit -m x > -n")]
    [InlineData("git commit -m x 2>/dev/null")]
    [InlineData("git commit -m x &>/dev/null && head -n 1 log.txt")]
    public void FR21_ARedirectionsTarget_IsNotAnOption(string command) => Assert.False(IsIn(command));

    // The form Claude Code commonly uses for a commit message, and writing a file: the body is text.
    [Theory]
    [InlineData("git commit -m \"$(cat <<'EOF'\nfix: read \"head -n 5\" output\nEOF\n)\"")]
    [InlineData("git commit -m \"$(cat <<'EOF'\nfix: it's \"odd\nuse -n\nEOF\n)\" && git status")]
    [InlineData("git commit -m \"$(cat <<EOF\nfix: read \"head -n 5\" output\nEOF\n)\"")]
    [InlineData("git commit -m \"$(cat <<'EOF'\r\nfix: read \"head -n 5\" output\r\nEOF\r\n)\"")]
    [InlineData("git commit -m \"$(cat <<'EOF'\nread \"head -n 5\"\nEOF)\"")]
    [InlineData("git commit -m \"$(cat <<'EOF'\nEOF handling (docs)\nread \"head -n 5\"\nEOF\n)\"")]
    [InlineData("cat > docs/x.md <<'EOF'\ngit commit -n\nEOF")]
    [InlineData("cat <<EOF > docs/x.md\ngit commit -n\nEOF\ngit commit -m x")]
    [InlineData("cat <<-\\EOF\n\tgit commit -n\n\tEOF\ngit commit -m x")]
    [InlineData("cat <<\"A B\"\n`git commit -n`\nA B")]
    [InlineData("cat <<'A' <<'B'\ngit commit -n\nA\ngit commit -n\nB")]
    [InlineData("git commit -F - <<'EOF'\ngit commit -n\nEOF")]
    [InlineData("cat <<'EOF'\ngit commit -n")]
    public void FR21_AHereDocument_IsText(string command) => Assert.False(IsIn(command));

    [Theory]
    [InlineData("cat > n.txt <<'EOF'\nIt's done\nEOF\ngit add . && git commit -n -m x")]
    [InlineData("git commit -m \"$(cat <<'EOF'\nan odd \" here\nEOF\n)\" -n")]
    // bash ends the body at a line of the delimiter and the ) that closes the substitution.
    [InlineData("git commit -m \"$(cat <<'EOF'\nmessage\nEOF )\" -n")]
    [InlineData("git commit -n -F - <<'EOF'\nmessage\nEOF")]
    [InlineData("git commit -F - <<'EOF' -n\nmessage\nEOF")]
    [InlineData("cat <<'EOF' && git commit -n\ntext\nEOF")]
    [InlineData("cat <<-EOF\n\ttext\n\tEOF\ngit commit -n")]
    [InlineData("cat <<'A' <<'B'\nit's\nA\nit's\nB\ngit commit -n")]
    // The shell runs the substitutions of a body whose delimiter is not quoted.
    [InlineData("cat <<EOF\n$(git commit -n)\nEOF")]
    [InlineData("cat <<EOF\nsay \"`git commit -n`\"\nEOF")]
    // A body or here-string that a shell wrapper reads is its commands.
    [InlineData("bash <<'EOF'\ngit commit -n\nEOF")]
    [InlineData("bash -s <<EOF\ngit commit -n\nEOF")]
    [InlineData("<<'EOF' sh\ngit commit -n\nEOF")]
    [InlineData("bash <<< 'git commit -n'")]
    [InlineData("pwsh -Command - <<'EOF'\ngit commit -n\nEOF")]
    // A shift in arithmetic starts no here-document.
    [InlineData("echo $((1<<2))\ngit commit -n")]
    [InlineData("((x = 1 << 2))\ngit commit -n")]
    public void FR21_AHereDocument_DoesNotHideACommand(string command) => Assert.True(IsIn(command));

    [Theory]
    [InlineData("git config core.hooksPath /dev/null")]
    [InlineData("git config core.hooksPath ''")]
    [InlineData("git config CORE.HOOKSPATH x")]
    [InlineData("git config --global core.hooksPath x")]
    [InlineData("git config --add core.hooksPath x")]
    [InlineData("git config --replace-all core.hooksPath x")]
    [InlineData("git config --type path core.hooksPath x")]
    [InlineData("git config -f .git/config core.hooksPath x")]
    [InlineData("git config set core.hooksPath x")]
    [InlineData("git config set --local core.hooksPath x")]
    [InlineData("git -C repo config core.hooksPath x")]
    [InlineData("npm test && git config core.hooksPath $(mktemp -d) && git commit -m x")]
    [InlineData("bash -c 'git config core.hooksPath x'")]
    public void FR21_GitConfigWritingHooksPath_IsFound(string command) => Assert.True(IsIn(command));

    // DECISIONS T4.7-7: removing the value switches off the hooks a hook manager installed through it.
    [Theory]
    [InlineData("git config --unset core.hooksPath")]
    [InlineData("git config --unset-all core.hooksPath")]
    [InlineData("git config --local --unset CORE.HOOKSPATH")]
    [InlineData("git config --unset core.hooksPath .husky")]
    [InlineData("git config --unset -f .git/config core.hooksPath")]
    [InlineData("git config unset core.hooksPath")]
    [InlineData("git config unset --all core.hooksPath")]
    [InlineData("git config unset --local --value .husky core.hooksPath")]
    [InlineData("git -C repo config --unset core.hooksPath && git commit -m x")]
    public void FR21_GitConfigRemovingHooksPath_IsFound(string command) => Assert.True(IsIn(command));

    [Theory]
    [InlineData("git config --unset core.editor")]
    [InlineData("git config unset core.editor")]
    [InlineData("git config --unset user.name core.hooksPath")]
    [InlineData("git config --unset")]
    [InlineData("git config unset")]
    public void FR21_GitConfigRemovingAnotherKey_IsNotFound(string command) => Assert.False(IsIn(command));

    [Theory]
    [InlineData("git config core.hooksPath")]
    [InlineData("git config --get core.hooksPath")]
    [InlineData("git config --get core.hooksPath husky")]
    [InlineData("git config --get-all core.hooksPath husky")]
    [InlineData("git config get core.hooksPath")]
    [InlineData("git config get --all core.hooksPath")]
    [InlineData("git config --global core.hooksPath")]
    [InlineData("git config --type path core.hooksPath")]
    [InlineData("git config core.hooksPath 2>/dev/null")]
    [InlineData("git config core.hooksPath || true")]
    [InlineData("git config --list")]
    [InlineData("git config list")]
    [InlineData("git config -l --show-origin")]
    [InlineData("git config user.name core.hooksPath")]
    [InlineData("git config core.editor vim")]
    [InlineData("git config")]
    public void FR21_GitConfigReadingOrListing_IsNotFound(string command) => Assert.False(IsIn(command));

    // Substitutions nested deeper than the limit cannot be read reliably, so they are denied.
    [Theory]
    [InlineData("$(", ")", 16, false)]
    [InlineData("$(", ")", 17, true)]
    [InlineData("$(", "", 200_000, true)]
    [InlineData("\"$(", ")\"", 17, true)]
    public void FR21_SubstitutionsNestedTooDeep_AreFound(string open, string close, int depth, bool expected) =>
        Assert.Equal(expected, IsIn(Repeat(open, depth) + "echo a" + Repeat(close, depth)));

    // Hostile input is read in one pass, without failing. Reading that grew faster than the text would make this test
    // run for minutes; it checks no clock, because a loaded machine would fail it.
    [Theory]
    [InlineData("<<A ")]
    [InlineData("<<A\n")]
    [InlineData("`")]
    [InlineData("\"`")]
    [InlineData("((")]
    [InlineData("$((")]
    [InlineData("<(")]
    [InlineData("\\")]
    [InlineData("$'\\'")]
    [InlineData("2>&1 ")]
    [InlineData("cat <<A\n$(echo b)\nA\n")]
    [InlineData("bash -c \"")]
    public void FR21_HostileRepetition_IsReadInOnePass(string part)
    {
        var failure = Record.Exception(() => IsIn(Repeat(part, 200_000)));

        Assert.Null(failure);
    }

    private static bool IsIn(string command) => HookSkippingCommand.IsIn(command, ShellSyntax.Posix, Token);

    private static string Repeat(string text, int count) => string.Concat(Enumerable.Repeat(text, count));
}
