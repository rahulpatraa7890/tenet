using System.Security.Cryptography;
using Tenet.Agent.Llm;

namespace Tenet.Agent.Tests.Llm;

// R-LLM-3 and SPEC.md §9.1 item 2 (DECISIONS P2-13): prompts are embedded files; the prompt version is the SHA-256 of
// the file's bytes.
public sealed class PromptLoaderTests
{
    internal static PromptLoader TestPrompts => new(typeof(PromptLoaderTests).Assembly, "Tenet.Agent.Tests.Prompts.");

    [Fact]
    public void Load_ReturnsTheTextAndTheSha256OfTheBytes()
    {
        using var stream = typeof(PromptLoaderTests).Assembly.GetManifestResourceStream("Tenet.Agent.Tests.Prompts.T1.md")!;
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        var bytes = copy.ToArray();

        var prompt = TestPrompts.Load("T1");

        Assert.Equal("T1", prompt.CallId);
        Assert.Equal(System.Text.Encoding.UTF8.GetString(bytes), prompt.Text);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(bytes)), prompt.Version);
        Assert.Matches("^[0-9a-f]{64}$", prompt.Version);
    }

    [Fact]
    public void Load_AMissingPrompt_IsAPackagingBug()
    {
        Assert.Throws<InvalidOperationException>(() => TestPrompts.Load("C9"));
    }

    [Fact]
    public void TenetsOwnLoader_ReadsTheAgentAssembly()
    {
        Assert.Throws<InvalidOperationException>(() => PromptLoader.ForTenet().Load("T1"));
    }
}
