using YamlDotNet.Serialization;

namespace Tenet.Cli.Init;

// The YAML shape of .tenet/installed.yml (SPEC.md §7.11, owner decision T1.15-j): yes/no flags for a fixed list, never a
// path. A mutable class with settable properties is what YamlDotNet's static context needs; it never leaves this folder.
// A key with no property here is an unknown key and fails.

[YamlSerializable]
internal sealed class InstalledDocument
{
    public int Version { get; set; }

    public bool ClaudeSettingsFile { get; set; }

    public bool ClaudeFolder { get; set; }

    public bool GitPreCommit { get; set; }

    public bool GitPostCommit { get; set; }

    public bool HuskyPreCommit { get; set; }

    public bool HuskyPostCommit { get; set; }

    public bool ClaudeHooksObject { get; set; }

    public bool ClaudeSessionStartList { get; set; }

    public bool ClaudePostModelSwitchList { get; set; }

    public bool ClaudePreToolUseList { get; set; }

    public bool ClaudePostToolUseList { get; set; }

    public bool ClaudeStopList { get; set; }
}
