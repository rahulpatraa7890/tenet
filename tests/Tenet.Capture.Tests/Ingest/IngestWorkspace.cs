using Microsoft.Data.Sqlite;
using Tenet.Capture.ClaudeCode;
using Tenet.Capture.Ingest;
using Tenet.Core.Domain;
using Tenet.Core.Redaction;
using Tenet.Core.Storage;
using Tenet.Core.Time;

namespace Tenet.Capture.Tests.Ingest;

/// <summary>
/// A throw-away repository folder with a migrated <c>.tenet/tenet.db</c> and a transcript file outside it, never the
/// real home folder (R-TEST-4), and the ingest pipeline wired to them with the real parser, redactor and stores.
/// </summary>
internal sealed class IngestWorkspace : IDisposable
{
    public const string SessionId = "0b9d6c2e-6f1a-4c3e-9a51-2f7d8e4b1a01";
    private static readonly DateTimeOffset StartedAt = new(2026, 11, 25, 10, 0, 0, TimeSpan.Zero);

    private readonly string folder = Path.Combine(Path.GetTempPath(), "tenet-tests", Guid.NewGuid().ToString("N"));

    private IngestWorkspace()
    {
        RepoRoot = Path.Combine(folder, "repo");
        Directory.CreateDirectory(Path.Combine(RepoRoot, ".tenet"));
        ClaudeFolder = Path.Combine(folder, "claude");
        TranscriptPath = Path.Combine(ClaudeFolder, "projects", "repo", SessionId + ".jsonl");
        Directory.CreateDirectory(Path.GetDirectoryName(TranscriptPath)!);
        Connections = new SqliteConnectionFactory(Path.Combine(RepoRoot, ".tenet", "tenet.db"));
    }

    public string RepoRoot { get; }

    public string TranscriptPath { get; }

    /// <summary>A fixture Claude Code data folder (R-TEST-4); the transcript lies in its projects folder.</summary>
    public string ClaudeFolder { get; }

    public ISqliteConnectionFactory Connections { get; }

    public IRedactor Redactor { get; } = Core.Redaction.Redactor.Create([]).Value;

    public RecordingLogger<TranscriptIngest> Log { get; } = new();

    public static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>Creates the workspace and registers the session with its transcript path.</summary>
    public static async Task<IngestWorkspace> CreateAsync(bool registerSession = true)
    {
        var workspace = new IngestWorkspace();
        var migrated = await new MigrationRunner(
                workspace.Connections, new FixedClock(StartedAt), TenetMigrations.CreateReader().Read())
            .MigrateAsync(Token);
        Assert.True(migrated.IsSuccess);
        if (registerSession)
        {
            Assert.True((await new SqliteSessionStore(workspace.Connections).AddAsync(
                new NewSession(SessionId, AiTool.ClaudeCode, workspace.Redactor.Redact("m"), workspace.TranscriptPath, StartedAt),
                Token)).Value);
        }

        return workspace;
    }

    public TranscriptIngest CreateIngest(ISqliteConnectionFactory? connections = null, ClaudeCodeTranscriptParser? parser = null) => new(
        parser ?? new ClaudeCodeTranscriptParser(),
        Redactor,
        new SqliteSessionStore(connections ?? Connections),
        new SqliteCaptureBatchStore(connections ?? Connections),
        Log);

    public async Task<Core.Results.Result<IngestOutcome>> IngestAsync()
    {
        var report = await CreateIngest().IngestAsync(RepoRoot, SessionId, Token);
        return report.IsSuccess
            ? Core.Results.Result<IngestOutcome>.Success(report.Value.Outcome)
            : Core.Results.Result<IngestOutcome>.Failure(report.Error);
    }

    public Task WriteTranscriptAsync(byte[] bytes) => File.WriteAllBytesAsync(TranscriptPath, bytes, Token);

    public async Task AppendTranscriptAsync(byte[] bytes)
    {
        await using var stream = new FileStream(TranscriptPath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
        await stream.WriteAsync(bytes, Token);
    }

    public async Task<long> ReadOffsetAsync() =>
        (await new SqliteSessionStore(Connections).GetAsync(SessionId, Token)).Value!.ReadOffset;

    public async Task<IReadOnlyList<Event>> EventsAsync() =>
        (await new SqliteEventStore(Connections).ListBySessionAsync(SessionId, Token)).Value;

    public async Task<IReadOnlyList<AiEdit>> AiEditsAsync() =>
        (await new SqliteAiEditStore(Connections).ListBySessionAsync(SessionId, Token)).Value;

    /// <summary>Every text value of every row of the capture tables, to search for a secret.</summary>
    public async Task<string> DumpAsync()
    {
        var text = new System.Text.StringBuilder();
        await using var connection = await Connections.OpenAsync(Token);
        foreach (var table in new[] { "sessions", "events", "ai_edits" })
        {
            await using var command = connection.CreateCommand();
            command.CommandText = $"SELECT * FROM {table};";
            await using var reader = await command.ExecuteReaderAsync(Token);
            while (await reader.ReadAsync(Token))
            {
                for (var i = 0; i < reader.FieldCount; i++)
                {
                    text.Append(reader.IsDBNull(i) ? string.Empty : reader.GetValue(i).ToString()).Append('\n');
                }
            }
        }

        return text.ToString();
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(folder, recursive: true);
    }

    private sealed class FixedClock(DateTimeOffset now) : IClock
    {
        public DateTimeOffset UtcNow { get; } = now;
    }
}
