using Tenet.Core.Results;

namespace Tenet.Core.Storage;

/// <summary>
/// The stored data a session's handoff state is built from (SPEC.md §7.10; DECISIONS P5-3 f; R-PAT-4): one query per
/// field, so a hook never loads a session's whole event list. Every member fails with DatabaseBusy.
/// </summary>
public interface IHandoffSourceStore
{
    /// <summary>
    /// The text of the session's newest <c>user_msg</c> event (transcript order: line offset, then seq), or null when it
    /// has none, or its payload has no string text.
    /// </summary>
    Task<Result<string?>> GetNewestUserMessageAsync(string sessionId, CancellationToken cancellationToken);

    /// <summary>
    /// The input JSON of the session's newest <c>tool_call</c> event of tool <paramref name="toolName"/> (transcript
    /// order), or null when it has none, or its payload has no string input.
    /// </summary>
    Task<Result<string?>> GetNewestToolInputAsync(string sessionId, string toolName, CancellationToken cancellationToken);

    /// <summary>Each file of the session's AI edits, with its newest edit and newest listing commit; in no set order.</summary>
    Task<Result<IReadOnlyList<EditedFile>>> ListEditedFilesAsync(string sessionId, CancellationToken cancellationToken);

    /// <summary>
    /// The <c>rule_statement</c> of the session's <c>chat</c> corrections that have one, oldest first (<c>ts</c>, then id).
    /// </summary>
    Task<Result<IReadOnlyList<string>>> ListChatRuleStatementsAsync(string sessionId, CancellationToken cancellationToken);
}
