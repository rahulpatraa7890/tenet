namespace Tenet.Agent.Llm;

/// <summary>
/// The run's LLM call budget is used up, so <see cref="BudgetedChatClient"/> sent no request (R-LLM-6). Thrown inside
/// the <c>IChatClient</c> pipeline; <see cref="LlmCallRunner"/> turns it into a clean stop.
/// </summary>
public sealed class LlmBudgetExhaustedException : Exception
{
    /// <summary>Creates the exception; its message is fixed text.</summary>
    public LlmBudgetExhaustedException()
        : base("The LLM call budget of this run is used up; no request was sent.")
    {
    }
}
