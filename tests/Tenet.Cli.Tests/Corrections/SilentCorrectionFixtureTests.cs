using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using Tenet.Agent.Corrections;
using Tenet.Capture.Commits;
using Tenet.Cli.Tests.Capture;
using Tenet.Core.Domain;
using Tenet.Core.Git;
using Tenet.Core.Processes;
using Tenet.Core.Redaction;
using Tenet.Core.Storage;
using Tenet.Core.Time;

namespace Tenet.Cli.Tests.Corrections;

/// <summary>
/// The FR-4 acceptance row (SPEC.md §10): fixture repositories prove each noise filter. Formatting-only, identical,
/// AI-authored, oversized and amended commits yield no correction; a real human change yields exactly one. Real git,
/// the real database and the composition root's noise filter chain; only the AI edits are stored directly, as capture
/// would store them (SPEC.md §7.1 step 6).
/// </summary>
public sealed class SilentCorrectionFixtureTests : IDisposable
{
    private const string File = "src/orders.ts";
    private const string OtherSession = "9606dcb1-ed3c-4998-a692-7f5abd042b46";
    private const int MaxCorrectionLines = 40;
    private static readonly DateTimeOffset CommitTime = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    private static readonly string AiText = string.Join('\n',
        "export function total(orders: Order[]): number {",
        "  let sum = 0;",
        "  for (const order of orders) {",
        "    sum += order.amount;",
        "  }",
        "  return sum;",
        "}",
        string.Empty);

    private readonly CaptureRepository repository = CaptureRepository.Create();
    private readonly IRedactor redactor = Redactor.Create([]).Value;

    public void Dispose() => repository.Dispose();

    [Fact]
    public async Task FR04_ARealHumanChange_YieldsExactlyOneCorrection()
    {
        await AiWritesAsync(CaptureRepository.SessionId, 100, File, AiText);
        await CommitAsync(AiText.Replace("    sum += order.amount;", "    sum += order.amount * order.quantity;", StringComparison.Ordinal));

        Assert.Equal(1, await DetectAsync());

        Assert.Equal(1L, await repository.ScalarAsync("SELECT COUNT(*) FROM corrections;"));
        Assert.Equal("    sum += order.amount;", await repository.ScalarAsync("SELECT before FROM corrections;"));
        Assert.Equal("    sum += order.amount * order.quantity;", await repository.ScalarAsync("SELECT after FROM corrections;"));
        Assert.Equal("typescript", await repository.ScalarAsync("SELECT language FROM corrections;"));
        Assert.Equal("silent_git", await repository.ScalarAsync("SELECT source FROM corrections;"));
    }

    [Fact]
    public async Task FR04_AnIdenticalCommit_YieldsNoCorrection()
    {
        await AiWritesAsync(CaptureRepository.SessionId, 100, File, AiText);
        await CommitAsync(AiText.Replace("\n", "\r\n", StringComparison.Ordinal));

        Assert.Equal(0, await DetectAsync());
        Assert.Equal(0L, await repository.ScalarAsync("SELECT COUNT(*) FROM corrections;"));
    }

    [Fact]
    public async Task FR04_AFormattingOnlyCommit_YieldsNoCorrection()
    {
        await AiWritesAsync(CaptureRepository.SessionId, 100, File, AiText);
        await CommitAsync(AiText.Replace("  let sum = 0;", "\tlet   sum=0 ;", StringComparison.Ordinal));

        Assert.Equal(0, await DetectAsync());
    }

    [Fact]
    public async Task FR04_AnAiAuthoredCommit_YieldsNoCorrection()
    {
        const string fromAnotherAiEdit = "    sum += order.amount ?? 0;";
        await AiWritesAsync(CaptureRepository.SessionId, 100, File, AiText);
        await AiWritesAsync(OtherSession, 50, "src/helpers.ts", $"// helper\n{fromAnotherAiEdit}\n");
        await CommitAsync(AiText.Replace("    sum += order.amount;", fromAnotherAiEdit, StringComparison.Ordinal));

        Assert.Equal(0, await DetectAsync());
    }

    [Fact]
    public async Task FR04_AnOversizedChange_YieldsNoCorrection()
    {
        var lines = Enumerable.Range(0, 120).Select(i => $"export const value{i} = {i};").ToArray();
        await AiWritesAsync(CaptureRepository.SessionId, 100, File, string.Join('\n', lines) + "\n");
        var rewritten = lines.Select((line, i) => i is >= 30 and < 30 + MaxCorrectionLines + 5 ? $"export const renamed{i} = {i} + 1;" : line);
        await CommitAsync(string.Join('\n', rewritten) + "\n");

        Assert.Equal(0, await DetectAsync());
    }

    [Fact]
    public async Task FR04_AnAmendedCommit_YieldsNoSecondCorrection()
    {
        await AiWritesAsync(CaptureRepository.SessionId, 100, File, AiText);
        await CommitAsync(AiText.Replace("  return sum;", "  return Math.round(sum);", StringComparison.Ordinal));
        Assert.Equal(1, await DetectAsync());

        repository.Git("commit", "--quiet", "--amend", "-m", "the same change, reworded");
        await RecordHeadAsync();

        Assert.Equal(0, await DetectAsync());
        Assert.Equal(1L, await repository.ScalarAsync("SELECT COUNT(*) FROM corrections;"));
    }

    [Fact]
    public async Task FR04_RunningAgain_FindsNothingNew_AndEveryAiEditIsMatched()
    {
        await AiWritesAsync(CaptureRepository.SessionId, 100, File, AiText);
        await CommitAsync(AiText.Replace("  let sum = 0;", "  let sum = 1;", StringComparison.Ordinal));
        Assert.Equal(1, await DetectAsync());

        Assert.Equal(0, await DetectAsync());
        Assert.Equal(0L, await repository.ScalarAsync("SELECT COUNT(*) FROM ai_edits WHERE matched_commit_sha IS NULL;"));
        Assert.Equal(0L, await repository.ScalarAsync("SELECT COUNT(*) FROM commits WHERE corrections_scanned_at IS NULL;"));
    }

    // DECISIONS P2-29 (e): a commit that deletes the AI-edited file has no committed text for it.
    [Fact]
    public async Task ACommitThatDeletesTheAiEditedFile_YieldsNoCorrection_AndIsScanned()
    {
        await AiWritesAsync(CaptureRepository.SessionId, 100, File, AiText);
        await CommitAsync(AiText);
        Assert.Equal(0, await DetectAsync());
        await AiWritesAsync(CaptureRepository.SessionId, 200, File, AiText, CommitTime.AddMinutes(5));

        repository.Git("rm", "--quiet", "--", File);
        repository.Git("commit", "--quiet", "-m", "delete");
        await RecordHeadAsync();

        Assert.Equal(0, await DetectAsync());
        Assert.Equal(0L, await repository.ScalarAsync("SELECT COUNT(*) FROM commits WHERE corrections_scanned_at IS NULL;"));
    }

    private static CancellationToken Token => CaptureRepository.Token;

    private IGitClient Git => new GitClient(repository.GitProcesses, GitLocators.OnPath(), repository.Root);

    private async Task MigrateAsync() =>
        Assert.True((await new MigrationRunner(repository.Connections, new SystemClock(), TenetMigrations.CreateReader().Read())
            .MigrateAsync(Token)).IsSuccess);

    // Stores an AI Write of the whole file, its edit event and its session, one minute before the commit.
    private async Task AiWritesAsync(string session, long lineOffset, string file, string text, DateTimeOffset? at = null)
    {
        await MigrateAsync();
        var when = at ?? CommitTime.AddMinutes(-1);
        await new SqliteSessionStore(repository.Connections).AddAsync(
            new NewSession(session, AiTool.ClaudeCode, redactor.Redact("claude-sonnet-4"), null, when), Token);
        var payload = new JsonObject
        {
            ["model"] = "claude-sonnet-4", ["tool"] = "Write", ["file"] = file, ["replaced"] = null, ["written"] = text,
            ["replace_all"] = false,
        };
        Assert.True((await new SqliteEventStore(repository.Connections).AddAsync(
            new NewEvent(session, lineOffset, 0, when, EventKind.Edit, redactor.Redact(file), redactor.Redact(payload.ToJsonString())),
            Token)).Value);
        Assert.True((await new SqliteAiEditStore(repository.Connections).AddAsync(
            new NewAiEdit(session, lineOffset, 0, redactor.Redact("claude-sonnet-4"), redactor.Redact(file), null, redactor.Redact(text), when, AiEditSource.Live),
            Token)).Value);
    }

    private async Task CommitAsync(string text)
    {
        Directory.CreateDirectory(Path.Combine(repository.Root, "src"));
        repository.CommitAt(File, text, "the developer's commit", CommitTime);
        await RecordHeadAsync();
    }

    private async Task RecordHeadAsync() =>
        Assert.True((await new CommitRecorder(Git, redactor, new SqliteCommitStore(repository.Connections), NullLogger<CommitRecorder>.Instance)
            .RecordHeadAsync(Token)).IsSuccess);

    private async Task<int> DetectAsync()
    {
        var connections = repository.Connections;
        var commits = new SqliteCommitStore(connections);
        var aiEdits = new SqliteAiEditStore(connections);
        var detector = new SilentGitCorrectionDetector(
            commits,
            aiEdits,
            new SqliteCorrectionStore(connections),
            Git,
            redactor,
            CompositionRoot.CreateNoiseFilterChain(MaxCorrectionLines),
            new SystemClock(),
            NullLogger<SilentGitCorrectionDetector>.Instance);
        var found = await detector.DetectAsync(Token);
        Assert.True(found.IsSuccess, found.IsSuccess ? null : found.Error.Message);
        return found.Value;
    }
}
