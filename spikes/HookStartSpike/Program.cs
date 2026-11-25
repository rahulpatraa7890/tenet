// T0.6 spike: what `tenet hook <tool> <event>` must do before real work: parse args, read the stdin payload,
// open the database (WAL, busy timeout), read the schema version, exit. Throw-away code (PLAN.md Phase 0).
using System.CommandLine;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Data.Sqlite;

var tool = new Argument<string>("tool");
var hookEvent = new Argument<string>("event");
var hook = new Command("hook") { tool, hookEvent };
hook.SetAction(parse =>
{
    var payload = JsonSerializer.Deserialize(Console.OpenStandardInput(), HookJsonContext.Default.HookPayload);
    var databasePath = Path.Combine(payload?.Cwd ?? ".", ".tenet", "tenet.db");
    using var connection = new SqliteConnection($"Data Source={databasePath};Pooling=False");
    connection.Open();
    using var command = connection.CreateCommand();
    command.CommandText = "PRAGMA journal_mode=WAL; PRAGMA busy_timeout=5000; CREATE TABLE IF NOT EXISTS schema_version(version INTEGER NOT NULL); INSERT INTO schema_version SELECT 1 WHERE NOT EXISTS (SELECT 1 FROM schema_version);";
    command.ExecuteNonQuery();
    command.CommandText = "SELECT max(version) FROM schema_version;";
    var version = command.ExecuteScalar();
    return version is long ? 0 : 3;
});
return new RootCommand("tenet hook start-time spike") { hook }.Parse(args).Invoke();

public sealed record HookPayload(
    [property: JsonPropertyName("session_id")] string SessionId,
    [property: JsonPropertyName("transcript_path")] string TranscriptPath,
    [property: JsonPropertyName("cwd")] string Cwd,
    [property: JsonPropertyName("hook_event_name")] string HookEventName);

[JsonSerializable(typeof(HookPayload))]
public sealed partial class HookJsonContext : JsonSerializerContext;
