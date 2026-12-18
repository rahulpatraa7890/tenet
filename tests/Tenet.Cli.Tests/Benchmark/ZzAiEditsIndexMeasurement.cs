using Microsoft.Data.Sqlite;

namespace Tenet.Cli.Tests.Benchmark;

// TEMPORARY: a one-off CI measurement for DECISIONS T5.1-c (no index on ai_edits.file); removed in the next commit.
[Trait("Category", "Measure")]
[Collection(BenchmarkCollection.Name)]
public sealed class ZzAiEditsIndexMeasurement : IDisposable
{
    private readonly BenchmarkRepository benchmark = new();
    private readonly string emptyFolder = Directory.CreateTempSubdirectory("tenet-tests-measure-").FullName;

    public void Dispose()
    {
        benchmark.Dispose();
        Directory.Delete(emptyFolder, recursive: true);
    }

    [Theory]
    [InlineData(100_000)]
    [InlineData(1_000_000)]
    public async Task Measure(int rows)
    {
        var token = TestContext.Current.CancellationToken;
        var tenet = new TimedTenet(HookProcessExecutable.FullPath(), emptyFolder);
        var repository = benchmark.Repository;
        var first = await tenet.RunAsync(["check", "--changed"], [], repository.Root, token);
        Assert.Equal(0, first.ExitCode);
        await repository.RegisterSessionAsync();
        var files = BenchmarkRepository.Fixture.SourceFiles.Select(file => file.Path).ToList();
        await using (var connection = new SqliteConnection($"Data Source={repository.DatabasePath};Pooling=False"))
        {
            await connection.OpenAsync(token);
            await using var transaction = connection.BeginTransaction();
            await using var insert = connection.CreateCommand();
            insert.CommandText = "INSERT INTO ai_edits (session_id, line_offset, seq, model, file, after_text, ts) VALUES ($s, $o, 0, 'm', $f, $t, $ts);";
            var s = insert.Parameters.Add("$s", SqliteType.Text);
            var o = insert.Parameters.Add("$o", SqliteType.Integer);
            var f = insert.Parameters.Add("$f", SqliteType.Text);
            var t = insert.Parameters.Add("$t", SqliteType.Text);
            var ts = insert.Parameters.Add("$ts", SqliteType.Text);
            for (var i = 0; i < rows; i++)
            {
                s.Value = Capture.CaptureRepository.SessionId;
                o.Value = i;
                f.Value = files[i % files.Count];
                t.Value = "export const value" + i + " = compute(input);\nreturn value" + i + ";";
                ts.Value = DateTimeOffset.UnixEpoch.AddSeconds(i).ToString("O");
                await insert.ExecuteNonQueryAsync(token);
            }

            await transaction.CommitAsync(token);
        }

        var without = await TimeAsync(tenet, repository.Root, token);
        var query = QueryTimes(repository.DatabasePath, files[0]);
        await using (var connection = new SqliteConnection($"Data Source={repository.DatabasePath};Pooling=False"))
        {
            await connection.OpenAsync(token);
            await using var index = connection.CreateCommand();
            index.CommandText = "CREATE INDEX measure_ai_edits_file ON ai_edits (file, ts);";
            await index.ExecuteNonQueryAsync(token);
        }

        var with = await TimeAsync(tenet, repository.Root, token);
        var queryWith = QueryTimes(repository.DatabasePath, files[0]);
        TestContext.Current.TestOutputHelper!.WriteLine($"MEASURE {rows} ai_edits rows: check without index {without.Summary}; with index {with.Summary}; query x20 without {query} ms, with {queryWith} ms");
    }

    private static double QueryTimes(string db, string file)
    {
        using var connection = new SqliteConnection($"Data Source={db};Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT id, session_id, line_offset, seq, model, file, before_hash, after_text, ts, source FROM ai_edits WHERE file = $file ORDER BY ts DESC, id DESC LIMIT 200;";
        command.Parameters.AddWithValue("$file", file);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        for (var i = 0; i < 20; i++)
        {
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
            }
        }

        return clock.Elapsed.TotalMilliseconds;
    }

    private static async Task<Timings> TimeAsync(TimedTenet tenet, string root, CancellationToken token)
    {
        var runs = new List<TimeSpan>();
        for (var i = 0; i < 22; i++)
        {
            var run = await tenet.RunAsync(["check", "--changed"], [], root, token);
            Assert.Equal(0, run.ExitCode);
            if (i >= 2)
            {
                runs.Add(run.Elapsed);
            }
        }

        return new Timings(runs);
    }
}
