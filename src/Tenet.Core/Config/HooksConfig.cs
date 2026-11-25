namespace Tenet.Core.Config;

/// <summary>The <c>hooks</c> section of the repo config (SPEC.md §5.2): which hooks are on.</summary>
/// <param name="ClaudeCode">Claude Code hooks.</param>
/// <param name="Cursor">Cursor hooks.</param>
/// <param name="PreCommit">The git pre-commit hook.</param>
/// <param name="PostCommit">The git post-commit hook.</param>
/// <param name="BypassGuard">Deny agent commits that skip hooks (SPEC.md §7.16).</param>
public sealed record HooksConfig(bool ClaudeCode, bool Cursor, bool PreCommit, bool PostCommit, bool BypassGuard);
