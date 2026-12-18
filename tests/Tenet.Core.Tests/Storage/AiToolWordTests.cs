using Tenet.Core.Domain;
using Tenet.Core.Storage;

namespace Tenet.Core.Tests.Storage;

// SPEC.md §7.10 (DECISIONS W4-f T5.4-5): HANDOFF.md names the tool by the word the sessions table stores.
public sealed class AiToolWordTests
{
    [Theory]
    [InlineData(AiTool.ClaudeCode, "claude-code")]
    [InlineData(AiTool.Cursor, "cursor")]
    public void FR14_TheToolWord_IsTheStoredText(AiTool tool, string word)
    {
        Assert.Equal(word, AiToolWord.Of(tool));
    }
}
