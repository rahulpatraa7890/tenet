namespace Tenet.Core.Domain;

/// <summary>Where a correction was observed. v1 only (R-ARCH-7): PR review and bug-fix sources are v2.</summary>
public enum CorrectionSource
{
    /// <summary>The user rejected AI work in chat and stated a rule (FR-5).</summary>
    Chat,

    /// <summary>A human changed AI-written lines before committing (FR-4).</summary>
    SilentGit,
}
