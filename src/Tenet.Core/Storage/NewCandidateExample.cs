using Tenet.Core.Domain;
using Tenet.Core.Redaction;

namespace Tenet.Core.Storage;

/// <summary>One example of a words or imported candidate to store (SPEC.md §7.5; DECISIONS P3-4 e); its code is redacted.</summary>
public sealed record NewCandidateExample(CandidateExampleKind Kind, Redacted<string> Code, CandidateExampleSource Source);
