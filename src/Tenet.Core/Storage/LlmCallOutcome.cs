namespace Tenet.Core.Storage;

/// <summary>How one LLM call ended, as <c>llm_usage.outcome</c> stores it (SPEC.md §9.1 item 3).</summary>
public enum LlmCallOutcome
{
    /// <summary><c>valid</c>: the output passed validation (also every cache hit).</summary>
    Valid,

    /// <summary><c>invalid</c>: the output failed validation, or its body was over the size limit (R-LLM-2).</summary>
    Invalid,

    /// <summary><c>timeout</c>: the call ran past its time limit (R-PERF-4).</summary>
    Timeout,

    /// <summary><c>failed</c>: the request failed (an HTTP error, a network failure).</summary>
    Failed,
}
