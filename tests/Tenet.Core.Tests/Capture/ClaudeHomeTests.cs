using Tenet.Core.Capture;

namespace Tenet.Core.Tests.Capture;

// SPEC.md §6 (IClaudeHome): the Claude Code data folder is CLAUDE_CONFIG_DIR, else ~/.claude. The values are passed in,
// so no test reads the real environment or home folder (R-TEST-4).
public sealed class ClaudeHomeTests
{
    private static readonly string Base = Path.Combine(Path.GetTempPath(), "tenet-tests-claude-home");

    [Fact]
    public void ClaudeConfigDir_WhenSet_IsTheFolder()
    {
        var configured = Path.Combine(Base, "custom");

        Assert.Equal(Path.GetFullPath(configured), new ClaudeHome(configured, Path.Combine(Base, "home")).Folder);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void WithoutClaudeConfigDir_TheFolderIsDotClaudeInTheHomeFolder(string? configured)
    {
        var home = Path.Combine(Base, "home");

        Assert.Equal(Path.Combine(Path.GetFullPath(home), ".claude"), new ClaudeHome(configured, home).Folder);
    }

    // A relative value has no fixed place, so the folder is unknown rather than guessed from the working folder.
    [Theory]
    [InlineData("relative/claude", "home-is-unused")]
    [InlineData(null, "relative-home")]
    [InlineData(null, null)]
    [InlineData(null, "")]
    public void ARelativeOrMissingValue_LeavesTheFolderUnknown(string? configured, string? home)
    {
        Assert.Null(new ClaudeHome(configured, home).Folder);
    }
}
