namespace Tenet.Core.Domain;

/// <summary>Where a rule candidate came from (ARCHITECTURE.md §5; SPEC.md §7.5, §7.17, §7.20).</summary>
public enum RuleCandidateOrigin
{
    /// <summary>Generated from a proposed cluster of corrections; its examples are the cluster's corrections.</summary>
    Learned,

    /// <summary>A rule a developer stated in words (<c>tenet learn --rule</c>), with confirmed examples.</summary>
    Words,

    /// <summary>A rule read from a rule pack (<c>tenet rule import</c>), with the pack's test cases as examples.</summary>
    Imported,
}
