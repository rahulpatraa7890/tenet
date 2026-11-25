namespace Tenet.Core.Config;

/// <summary>
/// The repo config <c>.tenet/config.yml</c> (SPEC.md §5.2). It has no LLM, endpoint, key or command setting, because
/// a repository is untrusted (R-SEC-9).
/// </summary>
/// <param name="Learning">The <c>learning</c> section.</param>
/// <param name="Rules">The <c>rules</c> section.</param>
/// <param name="Checks">The <c>checks</c> section.</param>
/// <param name="Hooks">The <c>hooks</c> section.</param>
/// <param name="Handoff">The <c>handoff</c> section.</param>
/// <param name="Redaction">The <c>redaction</c> section.</param>
public sealed record RepoConfig(
    LearningConfig Learning,
    RulesConfig Rules,
    ChecksConfig Checks,
    HooksConfig Hooks,
    HandoffConfig Handoff,
    RedactionConfig Redaction);
