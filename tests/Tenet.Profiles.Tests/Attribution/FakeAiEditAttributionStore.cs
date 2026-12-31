using Tenet.Core.Domain;
using Tenet.Core.Results;
using Tenet.Core.Storage;

namespace Tenet.Profiles.Tests.Attribution;

/// <summary>Answers with the edits given, newest first as the store returns them, and records each call.</summary>
internal sealed class FakeAiEditAttributionStore : IAiEditAttributionStore
{
    private static readonly DateTimeOffset At = new(2026, 12, 15, 9, 0, 0, TimeSpan.Zero);
    private readonly Result<IReadOnlyList<AiEdit>> answer;

    public FakeAiEditAttributionStore(params (string Model, string Written)[] newestFirst) =>
        answer = Result<IReadOnlyList<AiEdit>>.Success(
            [.. newestFirst.Select((edit, i) => new AiEdit(
                i + 1, "s", i, 0, edit.Model, "src/a.ts", null, edit.Written, At, AiEditSource.Live))]);

    public FakeAiEditAttributionStore(Error failure) => answer = Result<IReadOnlyList<AiEdit>>.Failure(failure);

    public List<(string File, int Limit)> Calls { get; } = [];

    public Task<Result<IReadOnlyList<AiEdit>>> ListNewestByFileAsync(string file, int limit, CancellationToken cancellationToken)
    {
        Calls.Add((file, limit));
        return Task.FromResult(answer);
    }
}
