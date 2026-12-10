using YamlDotNet.Serialization;

namespace Tenet.Core.Config.Yaml;

// The YAML shape of the repo config (SPEC.md §5.2). Mutable classes with settable properties are what YamlDotNet's
// static context needs (spike T0.5); they never leave this folder: callers get the immutable RepoConfig records.
// The defaults here are the defaults of SPEC.md §5.2. A key with no property here is an unknown key and fails.

[YamlSerializable]
internal sealed class RepoConfigDocument
{
    public int Version { get; set; }

    public LearningSection? Learning { get; set; } = new();

    public RulesSection? Rules { get; set; } = new();

    public ChecksSection? Checks { get; set; } = new();

    public HooksSection? Hooks { get; set; } = new();

    public HandoffSection? Handoff { get; set; } = new();

    public RedactionSection? Redaction { get; set; } = new();
}

[YamlSerializable]
internal sealed class LearningSection
{
    public bool Auto { get; set; } = true;

    public int ClusterThreshold { get; set; } = 3;

    public int BacktestCommits { get; set; } = 200;

    public int MaxGenerationAttempts { get; set; } = 3;

    public int MaxCorrectionLines { get; set; } = 40;

    public int HistoryDays { get; set; } = 30;
}

[YamlSerializable]
internal sealed class RulesSection
{
    public string? InitialMode { get; set; } = "warn";

    public int HealthWindowDays { get; set; } = 30;

    public int HealthMinSample { get; set; } = 10;

    public double MaxFalseAlarmRate { get; set; } = 0.10;
}

[YamlSerializable]
internal sealed class ChecksSection
{
    public int TimeoutMs { get; set; } = 2000;

    public bool ChangedLinesOnly { get; set; } = true;
}

[YamlSerializable]
internal sealed class HooksSection
{
    public bool ClaudeCode { get; set; } = true;

    public bool Cursor { get; set; } = true;

    public bool PreCommit { get; set; } = true;

    public bool PostCommit { get; set; } = true;

    public bool BypassGuard { get; set; } = true;
}

[YamlSerializable]
internal sealed class HandoffSection
{
    public bool Commit { get; set; }
}

[YamlSerializable]
internal sealed class RedactionSection
{
    public List<string?>? ExtraPatterns { get; set; } = [];
}
