namespace Tenet.Agent.Learning;

/// <summary>How a learn run ended (SPEC.md §9; DECISIONS P2-23, P2-32 (c)).</summary>
public enum LearnOutcome
{
    /// <summary>Every step ran (refused corrections, if any, are counted in <see cref="LearnRun.Refused"/>).</summary>
    Done,

    /// <summary>The call budget was used up: a clean stop with no later step (R-LLM-6).</summary>
    BudgetUsedUp,

    /// <summary>Another run holds a live lease; this run did nothing.</summary>
    AlreadyRunning,

    /// <summary>A step or the lease failed; the run stopped and kept the work done so far.</summary>
    Failed,
}
