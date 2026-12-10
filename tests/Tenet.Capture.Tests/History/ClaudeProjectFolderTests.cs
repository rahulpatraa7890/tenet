using Tenet.Capture.History;

namespace Tenet.Capture.Tests.History;

// The Claude Code projects folder name of a path (SPEC.md §7.18, owner decision P2-12 (a)): every character outside
// [A-Za-z0-9] becomes '-'; a folder matches when its name is the encoded root, or begins with it followed by '-'.
public sealed class ClaudeProjectFolderTests
{
    [Theory]
    [InlineData(@"D:\tenet", "D--tenet")]
    [InlineData("/home/dev/my.repo", "-home-dev-my-repo")]
    [InlineData(@"C:\Users\Dev\work_tree\naïve", "C--Users-Dev-work-tree-na-ve")]
    public void FR23_Encode_TurnsEveryCharacterOutsideAsciiLettersAndDigitsIntoADash(string root, string expected) =>
        Assert.Equal(expected, ClaudeProjectFolder.Encode(root));

    [Theory]
    [InlineData("D--tenet", true)]
    [InlineData("D--tenet-src", true)]
    [InlineData("D--tenet-old", true)]
    [InlineData("D--tenetx", false)]
    [InlineData("D--tene", false)]
    [InlineData("C--tenet", false)]
    public void FR23_AFolderMatches_WhenItIsTheEncodedRootOrBeginsWithItAndADash(string folder, bool expected) =>
        Assert.Equal(expected, ClaudeProjectFolder.Matches(folder, "D--tenet"));

    // The same root can be spelled in other letter case on Windows and macOS (a drive letter, say); the cwd check that
    // follows decides, in the same letter-case rules.
    [Fact]
    public void FR23_AFolderMatches_InTheLetterCaseRulesOfTheSystem() =>
        Assert.Equal(OperatingSystem.IsWindows() || OperatingSystem.IsMacOS(), ClaudeProjectFolder.Matches("d--TENET-src", "D--tenet"));
}
