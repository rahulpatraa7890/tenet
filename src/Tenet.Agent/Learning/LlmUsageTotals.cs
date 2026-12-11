using Tenet.Core.Storage;

namespace Tenet.Agent.Learning;

/// <summary>The LLM usage of one learn run, for its cost line (SPEC.md §9.1 item 3; DECISIONS P2-32 (b)).</summary>
/// <param name="CallsMade">Usage rows not answered from the cache: every request sent, an invalid-output retry included.</param>
/// <param name="FromCache">Calls answered from the result cache.</param>
/// <param name="Tokens">The tokens of every row, summed by kind.</param>
public sealed record LlmUsageTotals(int CallsMade, int FromCache, LlmTokenCounts Tokens);
