namespace Tenet.Agent.Llm;

/// <summary>
/// The LLM calls one <c>tenet learn</c> run may make (<c>llm.call_budget</c>, R-LLM-6). One instance per run, shared by
/// both tiers; a cache hit never takes from it (DECISIONS P2-19).
/// </summary>
public sealed class LlmCallBudget
{
    private readonly int limit;
    private int used;

    /// <summary>Creates a budget of <paramref name="limit"/> calls.</summary>
    public LlmCallBudget(int limit)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(limit);
        this.limit = limit;
    }

    /// <summary>The calls taken so far.</summary>
    public int Used => Volatile.Read(ref used);

    /// <summary>Takes one call; false, taking nothing, when the budget is used up.</summary>
    public bool TryTake()
    {
        while (true)
        {
            var current = Volatile.Read(ref used);
            if (current >= limit)
            {
                return false;
            }

            if (Interlocked.CompareExchange(ref used, current + 1, current) == current)
            {
                return true;
            }
        }
    }
}
