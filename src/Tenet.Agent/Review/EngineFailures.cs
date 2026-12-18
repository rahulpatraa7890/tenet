using Tenet.Core.Results;

namespace Tenet.Agent.Review;

/// <summary>
/// How review sorts the failure of a check engine step (DECISIONS P3-9 (r)): a problem of the rule files or of the
/// candidate's language only refuses the choice; anything else (ast-grep missing, timed out or failed) stops the session
/// as a check engine failure, exit 3. The engine passes the process runner's own errors through, so they are named
/// <see cref="ErrorCode.CheckEngineFailed"/> here.
/// </summary>
internal static class EngineFailures
{
    private static readonly HashSet<ErrorCode> RulesProblems =
        [ErrorCode.RuleInvalid, ErrorCode.PathIsLink, ErrorCode.ConfigInvalid, ErrorCode.FileWriteFailed];

    /// <summary>True when <paramref name="error"/> is a problem of the rule files or the language, not of the engine.</summary>
    public static bool IsRulesProblem(Error error) => RulesProblems.Contains(error.Code);

    /// <summary><paramref name="error"/> as a check engine failure, with its message.</summary>
    public static Error AsEngineFailure(Error error) =>
        error.Code == ErrorCode.CheckEngineFailed ? error : new Error(ErrorCode.CheckEngineFailed, error.Message);
}
