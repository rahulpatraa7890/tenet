using Tenet.Agent.Llm;
using Tenet.Core.Config;
using Tenet.Core.Processes;
using Tenet.Core.Results;

namespace Tenet.Cli.Learn;

/// <summary>
/// The real LLM clients of a learn run: proxy and certificate settings from the environment, the one HTTP owner
/// <see cref="LlmHttpClientFactory"/>, and <see cref="ChatClientFactory"/> (SPEC.md §5.1; DECISIONS P2-26). Disposing
/// it closes the HTTP clients.
/// </summary>
internal sealed class NetworkLearnLlm : ILearnLlm, IDisposable
{
    // R-PERF-4: one LLM HTTP request may take at most this long (DECISIONS P2-32 (g), the agent's choice for review).
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(120);

    private readonly IEnvironmentVariables environment;
    private LlmHttpClientFactory? http;

    public NetworkLearnLlm(IEnvironmentVariables environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        this.environment = environment;
    }

    public async Task<Result<LlmClients>> CreateAsync(LlmConfig config, LlmCallBudget budget, CancellationToken cancellationToken)
    {
        var settings = await new LlmNetworkSettingsReader(environment).ReadAsync(RequestTimeout, cancellationToken).ConfigureAwait(false);
        if (!settings.IsSuccess)
        {
            return Result<LlmClients>.Failure(settings.Error);
        }

        http?.Dispose();
        http = new LlmHttpClientFactory(settings.Value);
        return new ChatClientFactory(environment, http, http, new ExponentialRetryDelay()).Create(config, budget);
    }

    public void Dispose() => http?.Dispose();
}
