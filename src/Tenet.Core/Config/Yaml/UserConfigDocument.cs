using YamlDotNet.Serialization;

namespace Tenet.Core.Config.Yaml;

// The YAML shape of the user config (SPEC.md §5.1), with its defaults. There is deliberately no property for an API
// key: a key in the file is an unknown key and fails (R-SEC-2).

[YamlSerializable]
internal sealed class UserConfigDocument
{
    public int Version { get; set; }

    public LlmSection? Llm { get; set; } = new();
}

[YamlSerializable]
internal sealed class LlmSection
{
    public string? Provider { get; set; } = "anthropic";

    public string? SmallModel { get; set; } = "";

    public string? StrongModel { get; set; } = "";

    public string? BaseUrl { get; set; } = "";

    public string? ApiKeyEnv { get; set; } = "";

    public int CallBudget { get; set; } = 50;
}
