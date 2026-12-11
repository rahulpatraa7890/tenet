using Tenet.Agent.Llm;
using Tenet.Core.Config;
using Tenet.Core.Results;

namespace Tenet.Cli.Learn;

/// <summary>
/// Makes the LLM clients of one <c>tenet learn</c> run from the user config (SPEC.md §5.1, §9): the real one reaches the
/// configured provider; tests pass a scripted fake, so no request leaves the machine (R-TEST-4).
/// </summary>
internal interface ILearnLlm
{
    /// <summary>The clients of both tiers, each taking from <paramref name="budget"/>; ConfigInvalid when the provider cannot be reached as configured.</summary>
    Task<Result<LlmClients>> CreateAsync(LlmConfig config, LlmCallBudget budget, CancellationToken cancellationToken);
}
