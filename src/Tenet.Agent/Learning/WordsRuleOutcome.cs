namespace Tenet.Agent.Learning;

/// <summary>How one <c>tenet learn --rule</c> run ended (SPEC.md §7.17; DECISIONS P3-11).</summary>
public enum WordsRuleOutcome
{
    /// <summary>A candidate with origin words was stored.</summary>
    Stored,

    /// <summary>The developer cancelled; nothing was stored.</summary>
    Cancelled,

    /// <summary>No check could be written; nothing was stored.</summary>
    NotExpressible,

    /// <summary>The call budget was used up: a clean stop, nothing stored (R-LLM-6).</summary>
    BudgetUsedUp,

    /// <summary>Another learn holds a live lease; nothing ran.</summary>
    AlreadyRunning,

    /// <summary>A step failed; nothing was stored.</summary>
    Failed,
}
