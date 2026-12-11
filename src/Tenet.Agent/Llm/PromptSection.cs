using Tenet.Core.Redaction;

namespace Tenet.Agent.Llm;

/// <summary>
/// One delimited data section of a request (R-SEC-8): a fixed label from code and redacted text, so unredacted text
/// cannot be sent (R-SEC-1). The label must be a fixed identifier, <c>^[a-z][a-z0-9_]{0,31}$</c>.
/// </summary>
public sealed record PromptSection(string Label, Redacted<string> Text);
