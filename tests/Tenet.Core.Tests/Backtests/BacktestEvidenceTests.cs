using System.Text;
using System.Text.Json;
using Tenet.Core.Backtests;
using Tenet.Core.Redaction;

namespace Tenet.Core.Tests.Backtests;

// SPEC.md §7.6 "Evidence JSON" (DECISIONS P3-6 (j)): version 1, at most 100 past catches and 1,000 current hits listed,
// counts capped at 1,000,000, at most 256 KiB, every string redacted.
public sealed class BacktestEvidenceTests
{
    private const string ShaA = "a1b2c3d4e5f60718293a4b5c6d7e8f9012345678";
    private const string ShaB = "b1b2c3d4e5f60718293a4b5c6d7e8f9012345678";

    private static readonly IRedactor Redactor = Tenet.Core.Redaction.Redactor.Create([]).Value;

    [Fact]
    public void FR08_TheEvidenceJson_HasTheVersion1Shape()
    {
        var evidence = BacktestEvidence.Create(
            new BacktestWindow(CommitsScanned: 3, WindowLimit: 200, HistoryLimitReached: false, SkippedCommits: 0, SkippedFiles: 1),
            [new PastCatch(ShaA, ShaB, "src/a.ts", 4)],
            [new CurrentHit("src/b.ts", 9, new HitLabel(true, "a real call")), new CurrentHit("src/c.ts", 2, null)]);

        var json = BacktestEvidenceJson.Serialize(evidence, Redactor).Value;

        Assert.Equal(
            "{\"version\":1,\"commits_scanned\":3,\"window_limit\":200,\"history_limit_reached\":false,\"skipped_commits\":0,"
            + "\"skipped_files\":1,\"past_catch_count\":1,\"past_catches\":[{\"commit\":\"" + ShaA + "\",\"fixed_by\":\"" + ShaB
            + "\",\"file\":\"src/a.ts\",\"line\":4}],\"past_catches_truncated\":false,\"current_hit_count\":2,\"current_hits\":["
            + "{\"file\":\"src/b.ts\",\"line\":9,\"label\":{\"likely_real\":true,\"reason\":\"a real call\"}},"
            + "{\"file\":\"src/c.ts\",\"line\":2,\"label\":null}],\"current_hits_truncated\":false,\"current_hits_incomplete\":false}",
            json);
    }

    [Fact]
    public void FR08_AtMost100PastCatchesAnd1000CurrentHits_AreListed_WithExactCounts()
    {
        var evidence = BacktestEvidence.Create(
            Window(),
            [.. Enumerable.Range(1, 150).Select(line => new PastCatch(ShaA, ShaB, "a.ts", line))],
            [.. Enumerable.Range(1, 1200).Select(line => new CurrentHit("a.ts", line, null))]);

        Assert.Equal((150, 100, true), (evidence.PastCatchCount, evidence.PastCatches.Count, evidence.PastCatchesTruncated));
        Assert.Equal((1200, 1000, true), (evidence.CurrentHitCount, evidence.CurrentHits.Count, evidence.CurrentHitsTruncated));
        Assert.Equal(100, evidence.PastCatches[^1].Line);
        Assert.Equal(1000, evidence.CurrentHits[^1].Line);
    }

    [Fact]
    public void FR08_Counts_AreCappedAt1000000()
    {
        var hit = new CurrentHit("a.ts", 1, null);

        var evidence = BacktestEvidence.Create(Window(), [], [.. Enumerable.Repeat(hit, 1_000_001)]);

        Assert.Equal(1_000_000, evidence.CurrentHitCount);
    }

    // R-SEC-16: the stored JSON is at most 256 KiB; current hits are dropped from the end first, then past catches.
    [Fact]
    public void RSec16_TheJson_IsAtMost256KiB_DroppingCurrentHitsFirst()
    {
        var longPath = "src/" + new string('p', 400) + ".ts";
        var evidence = BacktestEvidence.Create(
            Window(),
            [.. Enumerable.Range(1, 100).Select(line => new PastCatch(ShaA, ShaB, longPath, line))],
            [.. Enumerable.Range(1, 1000).Select(line => new CurrentHit(longPath, line, null))]);

        var json = BacktestEvidenceJson.Serialize(evidence, Redactor).Value;

        Assert.True(Encoding.UTF8.GetByteCount(json) <= BacktestEvidenceJson.MaxBytes);
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        Assert.True(root.GetProperty("current_hits_truncated").GetBoolean());
        Assert.Equal(1000, root.GetProperty("current_hit_count").GetInt32());
        Assert.InRange(root.GetProperty("current_hits").GetArrayLength(), 1, 999);
        Assert.False(root.GetProperty("past_catches_truncated").GetBoolean());
        Assert.Equal(100, root.GetProperty("past_catches").GetArrayLength());
        Assert.Equal(1, root.GetProperty("current_hits")[0].GetProperty("line").GetInt32());
    }

    [Fact]
    public void RSec16_WhenCurrentHitsAreNotEnough_PastCatchesAreDroppedToo()
    {
        var longPath = "src/" + new string('p', 3000) + ".ts";
        var evidence = BacktestEvidence.Create(
            Window(), [.. Enumerable.Range(1, 100).Select(line => new PastCatch(ShaA, ShaB, longPath, line))], [new CurrentHit(longPath, 1, null)]);

        var json = BacktestEvidenceJson.Serialize(evidence, Redactor).Value;

        Assert.True(Encoding.UTF8.GetByteCount(json) <= BacktestEvidenceJson.MaxBytes);
        using var document = JsonDocument.Parse(json);
        Assert.Equal(0, document.RootElement.GetProperty("current_hits").GetArrayLength());
        Assert.True(document.RootElement.GetProperty("past_catches_truncated").GetBoolean());
        Assert.InRange(document.RootElement.GetProperty("past_catches").GetArrayLength(), 1, 99);
    }

    // R-SEC-1: a secret in a path or a C5 reason never reaches the stored JSON.
    [Fact]
    public void FR15_EveryStringInTheJson_IsRedacted()
    {
        const string Token = "ghp_0123456789abcdefghijklmnopqrstuvwxyz";
        var evidence = BacktestEvidence.Create(
            Window(), [new PastCatch(ShaA, ShaB, $"src/{Token}.ts", 1)], [new CurrentHit("a.ts", 1, new HitLabel(false, $"uses {Token}"))]);

        var json = BacktestEvidenceJson.Serialize(evidence, Redactor).Value;

        Assert.DoesNotContain(Token, json, StringComparison.Ordinal);
        Assert.Contains(ShaA, json, StringComparison.Ordinal);
    }

    private static BacktestWindow Window() => new(1, 200, false, 0, 0);

    // R-SEC-16: dropping entries always ends. A redactor that makes even the JSON of empty lists too large stops the
    // cutting once both lists are empty, instead of halving empty lists forever.
    [Fact]
    public void RSec16_WhenNothingIsLeftToDrop_TheCuttingStops()
    {
        var evidence = BacktestEvidence.Create(
            Window(), [new PastCatch(ShaA, ShaB, "a.ts", 1)], [new CurrentHit("a.ts", 1, null)]);

        var json = BacktestEvidenceJson.Serialize(evidence, new GrowingRedactor()).Value;

        using var document = JsonDocument.Parse(json[..json.IndexOf('\n', StringComparison.Ordinal)]);
        Assert.Equal(0, document.RootElement.GetProperty("current_hits").GetArrayLength());
        Assert.Equal(0, document.RootElement.GetProperty("past_catches").GetArrayLength());
        Assert.Equal(1, document.RootElement.GetProperty("past_catch_count").GetInt32());
    }

    // Refuses each string, so the whole JSON is redacted as one text, which it makes larger than the limit.
    private sealed class GrowingRedactor : IRedactor
    {
        public Redacted<string> Redact(string text) => text.StartsWith('{')
            ? new Redacted<string>(text + "\n" + new string('x', BacktestEvidenceJson.MaxBytes))
            : throw new ArgumentException("one string at a time is refused");
    }
}
