using Tenet.Core.Domain;
using Tenet.Core.Storage;

namespace Tenet.Core.Tests.Storage;

/// <summary>
/// A migrated temp database holding the two test sessions and one commit that corrections refer to, with builders for
/// chat and silent corrections (S-5: real SQLite).
/// </summary>
internal sealed class CorrectionStoreFixture : IDisposable
{
    public static readonly DateTimeOffset At = new(2026, 12, 10, 9, 15, 0, TimeSpan.Zero);

    private CorrectionStoreFixture(StoreDatabase database)
    {
        Database = database;
        Corrections = new SqliteCorrectionStore(database.Connections);
        Clusters = new SqliteClusterStore(database.Connections);
    }

    public StoreDatabase Database { get; }

    public SqliteCorrectionStore Corrections { get; }

    public SqliteClusterStore Clusters { get; }

    public static async Task<CorrectionStoreFixture> CreateAsync()
    {
        var database = await StoreDatabase.CreateAsync();
        var sessions = new SqliteSessionStore(database.Connections);
        foreach (var id in new[] { TestKeys.Session1, TestKeys.Session2 })
        {
            Assert.True((await sessions.AddAsync(
                new NewSession(id, AiTool.ClaudeCode, database.Redact("claude-sonnet"), null, At), StoreDatabase.Token)).IsSuccess);
        }

        foreach (var sha in new[] { TestKeys.Sha, TestKeys.OtherSha })
        {
            Assert.True((await new SqliteCommitStore(database.Connections).AddAsync(
                new NewCommit(sha, null, At, database.Redact("a"), database.Redact("m"), []), StoreDatabase.Token)).Value);
        }

        return new CorrectionStoreFixture(database);
    }

    public NewCorrection Chat(string sessionId, long lineOffset, string language = "typescript", string? ruleStatement = "Use the repository layer.") => new(
        EvidenceRef.ForChat(sessionId, lineOffset, 0),
        Database.Redact("claude-sonnet"),
        Database.Redact("src/routes/orders.ts"),
        Database.Redact(language),
        At,
        Database.Redact("db.query(1);"),
        Database.Redact("orderRepository.list();"),
        ruleStatement is null ? null : Database.Redact(ruleStatement));

    public NewCorrection Silent(string sessionId, string commitSha, int hunk, string language = "typescript") => new(
        EvidenceRef.ForSilentGit(commitSha, sessionId, 128, 2, hunk),
        Database.Redact("claude-sonnet"),
        Database.Redact("src/routes/orders.ts"),
        Database.Redact(language),
        At,
        Database.Redact("db.query(1);"),
        Database.Redact("orderRepository.list();"),
        null);

    /// <summary>Stores <paramref name="correction"/> and returns its id.</summary>
    public async Task<long> StoreAsync(NewCorrection correction)
    {
        Assert.True((await Corrections.AddAsync(correction, StoreDatabase.Token)).Value);
        return (await Corrections.GetAsync(correction.Evidence, StoreDatabase.Token)).Value!.Id;
    }

    public void Dispose() => Database.Dispose();
}
