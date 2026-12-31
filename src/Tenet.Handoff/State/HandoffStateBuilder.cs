using Tenet.Core.Handoff;
using Tenet.Core.Redaction;
using Tenet.Core.Results;
using Tenet.Core.Storage;

namespace Tenet.Handoff.State;

/// <summary>
/// Builds a session's handoff state from stored state only, with no git process and no LLM call (SPEC.md §7.10;
/// DECISIONS P5-3). Every value is redacted again before it is returned for storing (R-SEC-1).
/// </summary>
public sealed class HandoffStateBuilder : IHandoffStateBuilder
{
    /// <summary>The most characters of the task that are kept (R-SEC-16; DECISIONS P5-3 d).</summary>
    public const int MaxTaskLength = 2000;

    /// <summary>The most rejected approaches that are kept, the newest ones (DECISIONS P5-3 c).</summary>
    public const int MaxRejectedApproaches = 10;

    private readonly IHandoffSourceStore source;
    private readonly IRedactor redactor;

    /// <summary>Creates a builder that reads through <paramref name="source"/> and redacts with <paramref name="redactor"/>.</summary>
    public HandoffStateBuilder(IHandoffSourceStore source, IRedactor redactor)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(redactor);
        this.source = source;
        this.redactor = redactor;
    }

    /// <inheritdoc />
    public async Task<Result<HandoffState>> BuildAsync(string sessionId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sessionId);

        var task = await source.GetNewestUserMessageAsync(sessionId, cancellationToken).ConfigureAwait(false);
        if (!task.IsSuccess)
        {
            return Result<HandoffState>.Failure(task.Error);
        }

        var todos = await source.GetNewestToolInputAsync(sessionId, TodoList.ToolName, cancellationToken).ConfigureAwait(false);
        if (!todos.IsSuccess)
        {
            return Result<HandoffState>.Failure(todos.Error);
        }

        var files = await source.ListEditedFilesAsync(sessionId, cancellationToken).ConfigureAwait(false);
        if (!files.IsSuccess)
        {
            return Result<HandoffState>.Failure(files.Error);
        }

        var statements = await source.ListChatRuleStatementsAsync(sessionId, cancellationToken).ConfigureAwait(false);
        if (!statements.IsSuccess)
        {
            return Result<HandoffState>.Failure(statements.Error);
        }

        var progress = todos.Value is { } input ? TodoList.Read(input) : null;
        return Result<HandoffState>.Success(new HandoffState(
            sessionId,
            TaskText(task.Value),
            RedactEach(progress?.Done ?? []),
            progress?.Next is { } next ? redactor.Redact(next) : null,
            RedactEach(HalfDone(files.Value)),
            RedactEach(Rejected(statements.Value))));
    }

    // Redacted, then cut without splitting a surrogate pair, then redacted again (DECISIONS SEC-a, P5-3 d, h).
    private Redacted<string>? TaskText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var redacted = redactor.Redact(text).Value;
        if (redacted.Length <= MaxTaskLength)
        {
            return redactor.Redact(redacted);
        }

        var length = char.IsHighSurrogate(redacted[MaxTaskLength - 1]) ? MaxTaskLength - 1 : MaxTaskLength;
        return redactor.Redact(redacted[..length]);
    }

    // A file whose newest AI edit is later than the newest commit listing it, or that no commit lists (DECISIONS P5-3 b).
    private static IEnumerable<string> HalfDone(IReadOnlyList<EditedFile> files) =>
        files
            .Where(file => file.LastCommittedAt is not { } committed || file.LastEditedAt > committed)
            .Select(file => file.File)
            .Order(StringComparer.Ordinal);

    // Oldest first; blanks skipped, exact duplicates removed (the first kept), the newest ten kept (DECISIONS P5-3 c).
    private static IEnumerable<string> Rejected(IReadOnlyList<string> statements)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        return statements.Where(statement => !string.IsNullOrWhiteSpace(statement) && seen.Add(statement)).ToList()
            .TakeLast(MaxRejectedApproaches);
    }

    private List<Redacted<string>> RedactEach(IEnumerable<string> values) => [.. values.Select(redactor.Redact)];
}
