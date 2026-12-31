using Tenet.Core.Profiles;
using Tenet.Core.Redaction;
using Tenet.Core.Results;
using Tenet.Hooks.Checks;

namespace Tenet.Hooks.Tests.Checks;

// SPEC.md §4.2, §7.9 (DECISIONS T5.1-b, read by T4.6): at pre-commit an attribution the database cannot answer falls back
// to unknown and is logged, so a busy database never fails the check or blocks a commit by itself.
public sealed class FallbackModelAttributorTests
{
    private static readonly IRedactor Redactor = Tenet.Core.Redaction.Redactor.Create([]).Value;
    private static readonly ModelAttributionInput Input = new(Redactor.Redact("src/a.ts"), Redactor.Redact("db.query()"), null);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task FR13_AnAnswer_IsPassedOn()
    {
        var logger = new RecordingLogger();

        var model = await new FallbackModelAttributor(new Answering(Result<string>.Success("claude-haiku-5-5")), logger).AttributeAsync(Input, Token);

        Assert.Equal("claude-haiku-5-5", model.Value);
        Assert.Empty(logger.Entries);
    }

    [Fact]
    public async Task FR13_AFailure_IsUnknown_AndLogged()
    {
        var logger = new RecordingLogger();

        var model = await new FallbackModelAttributor(new Answering(Result<string>.Failure(new Error(ErrorCode.DatabaseBusy, "busy"))), logger)
            .AttributeAsync(Input, Token);

        Assert.Equal("unknown", model.Value);
        Assert.Single(logger.Entries);
    }

    private sealed class Answering(Result<string> answer) : IModelAttributor
    {
        public Task<Result<string>> AttributeAsync(ModelAttributionInput input, CancellationToken cancellationToken) => Task.FromResult(answer);
    }
}
