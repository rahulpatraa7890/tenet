namespace Tenet.Core.Corrections;

/// <summary>One link of the noise filter chain: drops a candidate silent correction for one reason (SPEC.md §7.2; R-PAT-6).</summary>
public interface INoiseFilter
{
    /// <summary>True when <paramref name="hunk"/> is noise and gives no correction.</summary>
    bool Drops(CandidateHunk hunk);
}
