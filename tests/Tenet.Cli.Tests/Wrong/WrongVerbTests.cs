using Tenet.Cli.Tests.Capture;
using Tenet.Cli.Tests.Learn;
using Tenet.Cli.Wrong;
using Tenet.Core.Capture;
using Tenet.Core.Checks;
using Tenet.Core.Config;
using Tenet.Core.Domain;
using Tenet.Core.Redaction;
using Tenet.Core.Results;
using Tenet.Core.Storage;
using Tenet.Core.Time;
using Tenet.Profiles.Feedback;

namespace Tenet.Cli.Tests.Wrong;

/// <summary>
/// <c>tenet wrong</c> through the CLI's composition root (SPEC.md §2, §4, §7.12; FR-12; DECISIONS W4-d T4.9 (1)) on a real
/// repository and database: each reason, and one test per exit code.
/// </summary>
[Trait("Category", "Integration")]
public sealed class WrongVerbTests : IDisposable
{
    private readonly CaptureRepository repository = CaptureRepository.Create();
    private readonly string configFolder = Directory.CreateTempSubdirectory("tenet-tests-user-config-").FullName;

    private static CancellationToken Token => CaptureRepository.Token;

    public void Dispose()
    {
        repository.Dispose();
        Directory.Delete(configFolder, recursive: true);
    }

    [Theory]
    [InlineData("mismatch", ViolationStatus.Wrong)]
    [InlineData("not-wanted", ViolationStatus.NotWanted)]
    public async Task FR12_EachReason_MarksTheViolation_AndSaysSo(string reason, ViolationStatus expected)
    {
        var id = await RecordAsync(RuleMode.Warn);
        var other = await RecordAsync(RuleMode.Warn, line: "console.log(2);");

        var (exitCode, stdout, stderr) = Wrong(id.ToString(System.Globalization.CultureInfo.InvariantCulture), "--reason", reason);

        Assert.Equal((0, $"tenet: violation {id} marked {reason}.\n", ""), (exitCode, stdout, stderr));
        Assert.Equal(expected, await StatusAsync(id));
        Assert.Equal(ViolationStatus.Open, await StatusAsync(other));
    }

    // A fixed violation can still be marked (DECISIONS W4-d T4.1 (3)).
    [Fact]
    public async Task FR12_AFixedViolation_CanBeMarked()
    {
        var id = await RecordAsync(RuleMode.Block);
        Assert.True((await Store().TransitionAsync([id], ViolationStatus.Fixed, null, Token)).Value);

        var (exitCode, _, _) = Wrong($"{id}", "--reason", "not-wanted");

        Assert.Equal(0, exitCode);
        Assert.Equal(ViolationStatus.NotWanted, await StatusAsync(id));
    }

    [Fact]
    public async Task FR12_AnUnknownId_IsExitOne()
    {
        var id = await RecordAsync(RuleMode.Warn);

        var (exitCode, stdout, stderr) = Wrong($"{id + 1}", "--reason", "mismatch");

        Assert.Equal((1, "", $"tenet wrong: unknown violation id {id + 1}.\n"), (exitCode, stdout, stderr));
    }

    [Fact]
    public void FR12_WithNoDatabaseYet_EveryIdIsUnknown_AndNoDatabaseIsCreated()
    {
        var (exitCode, _, stderr) = Wrong("1", "--reason", "mismatch");

        Assert.Equal((1, "tenet wrong: unknown violation id 1.\n"), (exitCode, stderr));
        Assert.False(File.Exists(repository.DatabasePath));
    }

    [Fact]
    public async Task FR12_AViolationAlreadyMarked_IsExitOne_WithTheReason()
    {
        var id = await RecordAsync(RuleMode.Warn);
        Assert.Equal(0, Wrong($"{id}", "--reason", "mismatch").ExitCode);

        var (exitCode, _, stderr) = Wrong($"{id}", "--reason", "not-wanted");

        Assert.Equal(1, exitCode);
        Assert.Equal($"tenet wrong: violation {id} is already marked mismatch; only an open or fixed violation can be marked.\n", stderr);
        Assert.Equal(ViolationStatus.Wrong, await StatusAsync(id));
    }

    [Fact]
    public async Task FR12_AShadowViolation_IsExitOne_WithTheReason()
    {
        var id = await RecordAsync(RuleMode.Shadow);

        var (exitCode, _, stderr) = Wrong($"{id}", "--reason", "mismatch");

        Assert.Equal(1, exitCode);
        Assert.Contains("shadow mode", stderr, StringComparison.Ordinal);
        Assert.Equal(ViolationStatus.Open, await StatusAsync(id));
    }

    [Theory]
    [InlineData("abc", "mismatch")]
    [InlineData("-1", "mismatch")]
    [InlineData("1.5", "mismatch")]
    [InlineData("1", "wrong")]
    [InlineData("1", "Mismatch")]
    [InlineData("1", "not_wanted")]
    public async Task FR12_ANonNumericIdOrABadReason_IsExitTwo(string id, string reason)
    {
        var recorded = await RecordAsync(RuleMode.Warn);

        var (exitCode, stdout, stderr) = Wrong(id, "--reason", reason);

        Assert.Equal((2, ""), (exitCode, stdout));
        Assert.StartsWith("tenet wrong: ", stderr, StringComparison.Ordinal);
        Assert.Equal(ViolationStatus.Open, await StatusAsync(recorded));
    }

    [Fact]
    public void FR12_AMissingReason_IsExitTwo() => Assert.Equal(2, Wrong("1").ExitCode);

    // SPEC.md §5.7, DECISIONS T4.9-a3: a database git tracks is refused as a setup error, exit 2, and nothing is marked.
    [Fact]
    public async Task FR12_ATrackedDatabase_IsExitTwo_AndNothingIsMarked()
    {
        var id = await RecordAsync(RuleMode.Warn);
        repository.Git("add", "--force", "--", ".tenet/tenet.db");
        repository.Git("commit", "--quiet", "-m", "plant a database");

        var (exitCode, stdout, stderr) = Wrong($"{id}", "--reason", "mismatch");

        Assert.Equal((2, ""), (exitCode, stdout));
        Assert.StartsWith("tenet wrong: ", stderr, StringComparison.Ordinal);
        Assert.Contains("tracked by git", stderr, StringComparison.Ordinal);
        Assert.Equal(ViolationStatus.Open, await StatusAsync(id));
    }

    // SPEC.md §5.7: a database file that is a link is refused as a setup error, exit 2; nothing is written through it.
    [Fact]
    public void FR12_ALinkedDatabase_IsExitTwo()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(repository.DatabasePath)!);
        var outside = Path.Combine(configFolder, "outside.db");
        File.WriteAllText(outside, "");
        DatabaseLinks.CreateOrSkip(repository.DatabasePath, outside);

        var (exitCode, _, stderr) = Wrong("1", "--reason", "mismatch");

        Assert.Equal(2, exitCode);
        Assert.Contains("link", stderr, StringComparison.Ordinal);
        Assert.Equal("", File.ReadAllText(outside));
    }

    // DECISIONS T4.10-r3: a failure of the health step after the mark is only a note on stderr, escaped for the terminal
    // (R-SEC-9), and the mark's exit code stays 0.
    [Fact]
    public async Task FR17_AHealthFailureAfterTheMark_IsAnEscapedNote_AndTheExitStaysZero()
    {
        var id = await RecordAsync(RuleMode.Warn);
        using var stdout = new StringWriter { NewLine = "\n" };
        using var stderr = new StringWriter { NewLine = "\n" };
        var handler = new WrongHandler(
            stdout,
            stderr,
            () => repository.Root,
            (_, _) => Task.FromResult(Result<FalseAlarmMarking?>.Success(new FalseAlarmMarking(Store()))),
            (_, _, _) => Task.FromResult(Result<IReadOnlyList<RuleDemotionNotice>>.Failure(new Error(ErrorCode.DatabaseBusy, "locked \u001b[2J"))));

        var exitCode = await handler.RunAsync($"{id}", "mismatch", Token);

        Assert.Equal(
            (0, $"tenet: violation {id} marked mismatch.\n", "tenet wrong: note: rule health was not evaluated: locked \\x1B[2J\n"),
            (exitCode, stdout.ToString(), stderr.ToString()));
        Assert.Equal(ViolationStatus.Wrong, await StatusAsync(id));
    }

    private (int ExitCode, string Stdout, string Stderr) Wrong(params string[] arguments)
    {
        using var stdout = new StringWriter { NewLine = "\n" };
        using var stderr = new StringWriter { NewLine = "\n" };
        var folders = new ConfigFolders(OperatingSystem.IsWindows(), configFolder, configFolder, configFolder);
        var environment = new CliEnvironment(stdout, stderr, repository.Root, folders, new ClaudeHome(repository.ClaudeFolder, null));
        var exitCode = CompositionRoot.Run(["wrong", .. arguments], environment, new ScriptedLearnLlm(), new RecordingStarter());
        return (exitCode, stdout.ToString(), stderr.ToString());
    }

    private SqliteViolationStore Store() => new(repository.Connections);

    private async Task<long> RecordAsync(RuleMode mode, string line = "console.log(1);")
    {
        Assert.True((await new MigrationRunner(repository.Connections, new SystemClock(), TenetMigrations.CreateReader().Read()).MigrateAsync(Token)).IsSuccess);
        var redactor = Redactor.Create([]).Value;
        var hash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(line)));
        var recorded = await Store().RecordAsync(
            [
                new NewViolation(
                    "no-console",
                    mode,
                    redactor.Redact(ModelName.Unknown),
                    null,
                    ViolationSource.Check,
                    null,
                    redactor.Redact("src/a.ts"),
                    3,
                    hash,
                    0,
                    new DateTimeOffset(2026, 12, 15, 10, 0, 0, TimeSpan.Zero),
                    ViolationStatus.Open,
                    null),
            ],
            Token);
        return Assert.Single(recorded.Value).Id;
    }

    private async Task<ViolationStatus> StatusAsync(long id) => (await Store().GetAsync(id, Token)).Value!.Status;
}
