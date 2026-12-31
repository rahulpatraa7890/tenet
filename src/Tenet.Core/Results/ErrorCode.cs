namespace Tenet.Core.Results;

/// <summary>The single list of expected-failure codes (R-ERR-1). Add a code only when a task needs it.</summary>
public enum ErrorCode
{
    /// <summary>A file that was expected (transcript, config, rule file) does not exist.</summary>
    FileNotFound,

    /// <summary>A config file is invalid: bad YAML, unknown key, forbidden key or wrong value.</summary>
    ConfigInvalid,

    /// <summary>A transcript line could not be parsed; it is skipped with a warning (R-ERR-2).</summary>
    TranscriptLineUnparseable,

    /// <summary>A git command failed or returned unusable output.</summary>
    GitFailed,

    /// <summary>The installed git is older than the version Tenet needs (2.45, SPEC.md §7.13).</summary>
    GitTooOld,

    /// <summary>The LLM refused the request or returned output that failed validation.</summary>
    LlmRefused,

    /// <summary>An external process or LLM call ran past its time limit (R-PERF-4).</summary>
    Timeout,

    /// <summary>An external process could not be started, for example because its executable is not installed.</summary>
    ProcessStartFailed,

    /// <summary>An external process wrote more to stdout than its request allows; it was stopped (R-SEC-16, SPEC.md §6).</summary>
    ProcessOutputTooLarge,

    /// <summary>The database was written by a newer Tenet; it is left unchanged (R-VER-5).</summary>
    DatabaseNewerThanTenet,

    /// <summary>The database stayed locked by another process past the busy timeout; a hook fails open (SPEC.md §5.7, §6).</summary>
    DatabaseBusy,

    /// <summary>The database file cannot be read as a SQLite database: it is damaged or not a database at all.</summary>
    DatabaseInvalid,

    /// <summary>A key or hash (commit sha, patch id, session id, content hash) is not in its expected format (SPEC.md §6).</summary>
    KeyFormatInvalid,

    /// <summary>A hook call named a tool that has no hook adapter.</summary>
    HookToolUnknown,

    /// <summary>A hook call named an event its tool's adapter does not handle.</summary>
    HookEventUnknown,

    /// <summary>A hook payload could not be read: not JSON, or a required field missing (SPEC.md §3.2).</summary>
    HookPayloadInvalid,

    /// <summary>A file or folder Tenet would write is a symbolic link, junction or other reparse point (R-SEC-6).</summary>
    PathIsLink,

    /// <summary>A file Tenet would add to is too large, not UTF-8 text, or in a shape Tenet does not edit safely.</summary>
    FileNotEditable,

    /// <summary>A file or folder could not be read or written (permissions, a locked file, a full disk).</summary>
    FileWriteFailed,

    /// <summary>The LLM call budget of this <c>tenet learn</c> run is used up; the run stops cleanly (R-LLM-6).</summary>
    LlmBudgetUsedUp,

    /// <summary>An LLM request failed: an HTTP error that is not transient, a network failure, or no API key.</summary>
    LlmRequestFailed,

    /// <summary>The check engine does not accept a rule (ast-grep exit 8; DECISIONS P3-2).</summary>
    RuleInvalid,

    /// <summary>The check engine failed or gave output Tenet cannot read, so the code was not fully checked (DECISIONS P3-2).</summary>
    CheckEngineFailed,

    /// <summary>A lifecycle was asked for a move it does not allow (R-PAT-8), such as reopening a closed cluster.</summary>
    TransitionNotAllowed,

    /// <summary>A run's lease (the <c>learn</c> lease) was taken over by another run as stale; this run stops (SPEC.md §9; DECISIONS P2-32 (f)).</summary>
    LeaseLost,

    /// <summary>Another proposed rule candidate already holds this rule id (DECISIONS P3-4 b).</summary>
    RuleIdInUse,

    /// <summary>A proposed cluster has no invalid example a rule can be checked against, so no rule is generated for it (DECISIONS P3-5 h).</summary>
    NoInvalidExample,

    /// <summary>The <c>EDITOR</c> environment variable is not set or is blank, so nothing can be edited (SPEC.md §7.7; DECISIONS P3-9 b).</summary>
    EditorUnavailable,

    /// <summary>The editor did not start or exited with a code other than 0; nothing was changed (SPEC.md §7.7; DECISIONS P3-9).</summary>
    EditorFailed,

    /// <summary>A file that is created only if it does not exist already exists; nothing was written (SPEC.md §7.7; DECISIONS P3-9 w).</summary>
    FileExists,

    /// <summary>An example or statement of a rule from words is blank, over its limits, or the examples lack an invalid or a valid one (SPEC.md §7.17; DECISIONS P3-11).</summary>
    ExampleInvalid,

    /// <summary>A path given on the command line is outside the repository root or has a <c>..</c> segment (DECISIONS W4-d T4.5 (7); R-SEC-9).</summary>
    PathOutsideRepository,
}
