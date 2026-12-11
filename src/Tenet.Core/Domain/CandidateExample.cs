namespace Tenet.Core.Domain;

/// <summary>One stored example of a words or imported rule candidate (SPEC.md §7.5; DECISIONS P3-4 e); <c>Code</c> is redacted.</summary>
public sealed record CandidateExample(CandidateExampleKind Kind, string Code, CandidateExampleSource Source);
