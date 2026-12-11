using Tenet.Core.Redaction;

namespace Tenet.Core.Storage;

/// <summary>A validated LLM output to cache; the output is redacted JSON (R-SEC-1, SPEC.md §9.1 item 2).</summary>
public sealed record NewLlmResult(LlmResultKey Key, Redacted<string> OutputJson, DateTimeOffset CreatedAt);
