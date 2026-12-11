namespace Tenet.Core.Domain;

/// <summary>Who wrote a candidate example, so review can show it (SPEC.md §7.7; DECISIONS P3-4 e).</summary>
public enum CandidateExampleSource
{
    /// <summary>The developer gave it (<c>--bad</c>, <c>--good</c> or an edit before confirming, SPEC.md §7.17).</summary>
    Developer,

    /// <summary>Call C6 wrote it (SPEC.md §7.17).</summary>
    Llm,

    /// <summary>A rule pack's test case (SPEC.md §7.20).</summary>
    Pack,
}
