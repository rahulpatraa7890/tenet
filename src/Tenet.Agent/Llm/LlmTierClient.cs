using Microsoft.Extensions.AI;

namespace Tenet.Agent.Llm;

/// <summary>The client of one tier and the model name it is bound to (from the user config, R-LLM-4).</summary>
public sealed record LlmTierClient(string Model, IChatClient Client);
