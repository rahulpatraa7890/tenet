using System.ClientModel;

namespace Tenet.Agent.Llm;

/// <summary>
/// Reads an HTTP failure of either client: <see cref="LlmHttpException"/> from the Anthropic adapter and
/// <see cref="ClientResultException"/> from the OpenAI client (SPEC.md §9.1; DECISIONS P2-18, P2-19).
/// </summary>
internal static class LlmFailure
{
    private const int TooManyRequests = 429;
    private const int BadRequest = 400;
    private const int FirstServerError = 500;

    /// <summary>The HTTP status of the failure, or null when it carries none (0 means no response at all).</summary>
    public static int? Status(Exception exception) => exception switch
    {
        LlmHttpException http => http.StatusCode,
        ClientResultException { Status: > 0 } client => client.Status,
        _ => null,
    };

    /// <summary>True for 429 and 5xx: retried at most twice with backoff (DECISIONS P2-19).</summary>
    public static bool IsTransient(Exception exception) =>
        Status(exception) is TooManyRequests or >= FirstServerError;

    /// <summary>
    /// True for a 400 whose error text names the effort parameter (<c>effort</c>, <c>reasoning_effort</c>): the model
    /// does not accept it, so the request is sent once more without it (SPEC.md §9.1 item 5; DECISIONS P2-18).
    /// </summary>
    public static bool IsEffortRejected(Exception exception) =>
        Status(exception) == BadRequest && ErrorText(exception).Contains("effort", StringComparison.OrdinalIgnoreCase);

    private static string ErrorText(Exception exception) => exception switch
    {
        LlmHttpException http => http.ProviderMessage,
        _ => exception.Message,
    };
}
