using System.Reflection;
using System.Security.Cryptography;
using System.Text;

namespace Tenet.Agent.Llm;

/// <summary>
/// Reads the prompt files embedded as <c>&lt;prefix&gt;&lt;call id&gt;.md</c>, one per call (R-LLM-3). They are Tenet's
/// own files, so they have no size limit (DECISIONS P2-25); a missing one is a packaging bug and throws.
/// </summary>
public sealed class PromptLoader
{
    /// <summary>The resource name prefix of Tenet's prompts (set by <c>LogicalName</c> in Tenet.Agent.csproj).</summary>
    public const string ResourcePrefix = "Tenet.Agent.Prompts.";

    private readonly Assembly assembly;
    private readonly string resourcePrefix;

    /// <summary>Creates a loader for the resources of <paramref name="assembly"/> under <paramref name="resourcePrefix"/>.</summary>
    public PromptLoader(Assembly assembly, string resourcePrefix)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        ArgumentException.ThrowIfNullOrWhiteSpace(resourcePrefix);

        this.assembly = assembly;
        this.resourcePrefix = resourcePrefix;
    }

    /// <summary>The loader for the prompts embedded in Tenet.Agent.</summary>
    public static PromptLoader ForTenet() => new(typeof(PromptLoader).Assembly, ResourcePrefix);

    /// <summary>The prompt of <paramref name="callId"/>.</summary>
    public PromptFile Load(string callId)
    {
        var name = resourcePrefix + callId + ".md";
        using var stream = assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"The prompt file '{name}' is not embedded.");
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        var bytes = copy.ToArray();

        return new PromptFile(callId, Encoding.UTF8.GetString(bytes), Convert.ToHexStringLower(SHA256.HashData(bytes)));
    }
}
