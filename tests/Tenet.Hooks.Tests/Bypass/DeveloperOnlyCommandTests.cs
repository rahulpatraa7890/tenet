using Tenet.Hooks.Bypass;

namespace Tenet.Hooks.Tests.Bypass;

/// <summary>
/// A shell command that runs <c>tenet wrong</c>, <c>tenet rule mode</c>, <c>tenet review</c> or <c>tenet fix</c> (SPEC.md
/// §7.16, DECISIONS W4-f T4.6-1, T4.7-2): matched in the text read as for <c>TENET_BYPASS</c>, in any letter case, as
/// whole words.
/// </summary>
public sealed class DeveloperOnlyCommandTests
{
    [Theory]
    [InlineData("tenet wrong 12 --reason mismatch")]
    [InlineData("tenet rule mode no-console warn")]
    [InlineData("tenet review")]
    [InlineData("tenet fix --files a.ts")]
    [InlineData("tenet fix")]
    [InlineData("tenet rule mode")]
    // In any command of a line, through a path or with .exe, in any letter case.
    [InlineData("npm test && tenet wrong 3 --reason not-wanted")]
    [InlineData("./tenet review")]
    [InlineData("/usr/local/bin/tenet fix")]
    [InlineData("C:\\tools\\tenet.exe wrong 1 --reason mismatch")]
    [InlineData("TENET.EXE Fix")]
    [InlineData("Tenet Rule Mode no-console off")]
    [InlineData("tenet\trule \t mode no-console off")]
    [InlineData("echo y | tenet review")]
    [InlineData("(tenet fix)")]
    [InlineData("$(tenet wrong 1 --reason mismatch)")]
    [InlineData("tenet fix; echo done")]
    // Quoting and escapes that the shell removes do not hide the command; nor does a shell wrapper.
    [InlineData("\"tenet\" 'wrong' 1 --reason mismatch")]
    [InlineData("ten\\et review")]
    [InlineData("tenet re\\\nview")]
    [InlineData("bash -c \"tenet review\"")]
    // Ambiguous shapes are denied, as for TENET_BYPASS: a command that only mentions one.
    [InlineData("git commit -m \"tenet fix notes\"")]
    [InlineData("echo tenet review")]
    public void FR21_ACommandThatRunsADeveloperOnlyVerb_IsFound(string command) =>
        Assert.True(DeveloperOnlyCommand.IsIn(command));

    [Theory]
    [InlineData("")]
    [InlineData("tenet check --staged")]
    [InlineData("tenet rule test")]
    [InlineData("tenet doctor")]
    [InlineData("tenet handoff")]
    [InlineData("tenet backtest no-console")]
    [InlineData("tenet")]
    // Not whole words.
    [InlineData("tenet fixture")]
    [InlineData("tenet fix-all")]
    [InlineData("tenet reviewed")]
    [InlineData("tenet wrongly")]
    [InlineData("tenet rule modes")]
    [InlineData("tenet rules mode")]
    [InlineData("mytenet fix")]
    [InlineData("my-tenet fix")]
    [InlineData("ls .tenet review")]
    [InlineData("tenetfix")]
    [InlineData("tenet_fix")]
    [InlineData("TENET_BYPASS")]
    // Separated by more than spaces: another command, or another word in between.
    [InlineData("tenet\nfix")]
    [InlineData("tenet; fix")]
    [InlineData("tenet check fix")]
    [InlineData("tenet rule export mode")]
    public void FR21_ACommandWithoutADeveloperOnlyVerb_IsNotFound(string command) =>
        Assert.False(DeveloperOnlyCommand.IsIn(command));
}
