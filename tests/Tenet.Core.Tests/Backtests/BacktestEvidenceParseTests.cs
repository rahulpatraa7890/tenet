using Tenet.Core.Backtests;
using Tenet.Core.Redaction;
using Tenet.Core.Results;

namespace Tenet.Core.Tests.Backtests;

// SPEC.md §7.7 (DECISIONS P3-9 (a)): tenet review reads the candidate's backtest_json back into the evidence it shows and
// whose counts the rule file records; anything that is not version-1 evidence is refused.
public sealed class BacktestEvidenceParseTests
{
    private const string ShaA = "a1b2c3d4e5f60718293a4b5c6d7e8f9012345678";
    private const string ShaB = "b1b2c3d4e5f60718293a4b5c6d7e8f9012345678";

    private static readonly IRedactor Redactor = Tenet.Core.Redaction.Redactor.Create([]).Value;

    [Fact]
    public void FR09_StoredEvidence_ReadsBackAsTheSameEvidence()
    {
        var evidence = BacktestEvidence.Create(
            new BacktestWindow(3, 200, HistoryLimitReached: true, SkippedCommits: 1, SkippedFiles: 2),
            [new PastCatch(ShaA, ShaB, "src/a.ts", 4)],
            [new CurrentHit("src/b.ts", 9, new HitLabel(true, "a real call")), new CurrentHit("src/c.ts", 2, null)]) with { CurrentHitsIncomplete = true };

        var parsed = BacktestEvidenceJson.Parse(BacktestEvidenceJson.Serialize(evidence, Redactor).Value);

        Assert.True(parsed.IsSuccess, parsed.IsSuccess ? null : parsed.Error.Message);
        var read = parsed.Value;
        Assert.Equal(
            (3, 200, true, 1, 2, 1, false, 2, false, true),
            (read.CommitsScanned, read.WindowLimit, read.HistoryLimitReached, read.SkippedCommits, read.SkippedFiles, read.PastCatchCount,
             read.PastCatchesTruncated, read.CurrentHitCount, read.CurrentHitsTruncated, read.CurrentHitsIncomplete));
        Assert.Equal([new PastCatch(ShaA, ShaB, "src/a.ts", 4)], read.PastCatches);
        Assert.Equal([new CurrentHit("src/b.ts", 9, new HitLabel(true, "a real call")), new CurrentHit("src/c.ts", 2, null)], read.CurrentHits);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("""{"past_catches":2,"current_hits":0}""")]
    [InlineData("null")]
    public void FR09_TextThatIsNotEvidence_IsConfigInvalid(string json)
    {
        var parsed = BacktestEvidenceJson.Parse(json);

        Assert.False(parsed.IsSuccess);
        Assert.Equal(ErrorCode.ConfigInvalid, parsed.Error.Code);
    }

    [Fact]
    public void FR09_AnotherVersion_IsConfigInvalid()
    {
        var json = BacktestEvidenceJson.Serialize(BacktestEvidence.Create(new BacktestWindow(1, 200, false, 0, 0), [], []), Redactor).Value
            .Replace("\"version\":1", "\"version\":2", StringComparison.Ordinal);

        Assert.Equal(ErrorCode.ConfigInvalid, BacktestEvidenceJson.Parse(json).Error.Code);
    }

    [Theory]
    [InlineData("\"past_catch_count\":0", "\"past_catch_count\":-1")]
    [InlineData("\"past_catch_count\":0", "\"past_catch_count\":1000001")]
    [InlineData("\"current_hit_count\":0", "\"current_hit_count\":-5")]
    public void FR09_ACountOutsideTheRuleFilesRange_IsConfigInvalid(string from, string to)
    {
        var json = BacktestEvidenceJson.Serialize(BacktestEvidence.Create(new BacktestWindow(1, 200, false, 0, 0), [], []), Redactor).Value
            .Replace(from, to, StringComparison.Ordinal);

        Assert.Equal(ErrorCode.ConfigInvalid, BacktestEvidenceJson.Parse(json).Error.Code);
    }
}
