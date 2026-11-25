namespace Tenet.Core.Domain;

/// <summary>Fixed model names (R-CODE-5). Real model names come from hooks, transcripts and config.</summary>
public static class ModelName
{
    /// <summary>The model could not be determined (SPEC.md §7.9); such violations are left out of profiles.</summary>
    public const string Unknown = "unknown";
}
