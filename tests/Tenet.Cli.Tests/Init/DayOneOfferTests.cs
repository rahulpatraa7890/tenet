using Tenet.Cli.Init;
using Tenet.Cli.Tests.Capture;
using Tenet.Core.Capture;
using Tenet.Core.Config;
using Tenet.Core.Results;

namespace Tenet.Cli.Tests.Init;

/// <summary>
/// How <c>tenet init</c> ends (SPEC.md §7.18 step 4; DECISIONS W4-f T3.14-1 … T3.14-3): it offers the history import and,
/// when an LLM provider is set, prints the <c>tenet learn</c> command; it never calls an LLM itself.
/// </summary>
[Trait("Category", "Integration")]
public sealed class DayOneOfferTests : IDisposable
{
    private const string HistorySession = "5f1d7c2a-0b3e-4a6f-9c8d-1e2f3a4b5c6d";

    private const string Question = "Import this repository's existing Claude Code history now (no network)? [y/N] ";

    private const string SyncHistoryLine =
        "tenet init: note: To import this repository's existing Claude Code history (no network), run tenet sync --history.\n";

    private const string LearnLine =
        "tenet init: note: To propose rules from that history, run tenet learn; it sends redacted corrections to your LLM provider.\n";

    private const string OllamaConfig =
        "version: 1\nllm:\n  provider: ollama\n  small_model: small-model\n  strong_model: strong-model\n  call_budget: 10\n";

    private readonly CaptureRepository repository = CaptureRepository.Create(config: null);
    private readonly string configFolder = Directory.CreateTempSubdirectory("tenet-tests-user-config-").FullName;

    public void Dispose()
    {
        repository.Dispose();
        Directory.Delete(configFolder, recursive: true);
    }

    // T3.14-1: not both terminals, so no question: the command is printed and nothing is imported.
    [Fact]
    public void FR23_Init_WhenNotATerminal_PrintsTheSyncHistoryCommand_AndImportsNothing()
    {
        repository.WriteHistoryTranscript(HistorySession);

        var (exitCode, stdout, stderr) = Init(terminal: false, answer: "y\n");

        Assert.Equal((0, ""), (exitCode, stderr));
        Assert.EndsWith(SyncHistoryLine, stdout, StringComparison.Ordinal);
        Assert.DoesNotContain(Question, stdout, StringComparison.Ordinal);
        Assert.False(File.Exists(repository.DatabasePath));
    }

    // T3.14-1, T3.14-2: on a terminal the question is asked; y imports in-process and prints sync's messages.
    [Fact]
    public async Task FR23_Init_OnATerminal_AnsweredYes_ImportsTheHistory_AndPrintsSyncsMessages()
    {
        repository.WriteHistoryTranscript(HistorySession);

        var (exitCode, stdout, stderr) = Init(terminal: true, answer: "y\n");

        Assert.Equal((0, ""), (exitCode, stderr));
        Assert.Contains(
            Question + "tenet: synced: 0 session(s) with new transcript lines, 1 new commit(s) recorded.\n"
            + "tenet: history: 1 transcript(s) imported, ",
            stdout,
            StringComparison.Ordinal);
        Assert.DoesNotContain(SyncHistoryLine, stdout, StringComparison.Ordinal);
        Assert.Equal(1L, await repository.ScalarAsync($"SELECT COUNT(*) FROM ai_edits WHERE session_id = '{HistorySession}' AND source = 'history';"));
    }

    // T3.14-1: the default is No: an empty answer, any other answer and the end of input import nothing.
    [Theory]
    [InlineData("\n")]
    [InlineData("n\n")]
    [InlineData("yes please\n")]
    [InlineData("")]
    public void Init_OnATerminal_NotAnsweredYes_ImportsNothing(string answer)
    {
        repository.WriteHistoryTranscript(HistorySession);

        var (exitCode, stdout, stderr) = Init(terminal: true, answer: answer);

        Assert.Equal((0, ""), (exitCode, stderr));
        Assert.Contains(Question, stdout, StringComparison.Ordinal);
        Assert.DoesNotContain("tenet: synced:", stdout, StringComparison.Ordinal);
        Assert.False(File.Exists(repository.DatabasePath));
    }

    // T3.14-2: a failed import prints its own line and leaves init's exit code as it was.
    [Fact]
    public void Init_WhenTheImportFails_PrintsTheFailure_AndKeepsInitsExitCode()
    {
        Directory.CreateDirectory(Path.Combine(repository.Root, ".tenet"));
        File.WriteAllText(repository.DatabasePath, "planted database");
        repository.Git("add", "--force", "--", ".tenet/tenet.db");
        repository.Git("commit", "--quiet", "-m", "plant a database");

        var (exitCode, stdout, stderr) = Init(terminal: true, answer: "y\n");

        Assert.Equal(0, exitCode);
        Assert.DoesNotContain("tenet: synced:", stdout, StringComparison.Ordinal);
        Assert.StartsWith("tenet: history import failed: ", stderr, StringComparison.Ordinal);
        Assert.Contains("tracked by git", stderr, StringComparison.Ordinal);
        Assert.EndsWith("; run tenet sync --history later\n", stderr, StringComparison.Ordinal);
    }

    // T3.14-6: a database that is not SQLite makes the import throw; that is a failed import, not an internal error, so
    // init keeps its exit code and the learn line is still printed.
    [Fact]
    public void FR23_Init_WhenTheDatabaseIsNotSqlite_ReportsAFailedImport_AndKeepsInitsExitCode()
    {
        UserConfig(OllamaConfig);
        Directory.CreateDirectory(Path.Combine(repository.Root, ".tenet"));
        File.WriteAllText(repository.DatabasePath, new string('x', 200));

        var (exitCode, stdout, stderr) = Init(terminal: true, answer: "y\n");

        Assert.Equal(0, exitCode);
        Assert.Equal("tenet: history import failed: SqliteException; run tenet sync --history later\n", stderr);
        Assert.EndsWith(Question + LearnLine, stdout, StringComparison.Ordinal);
    }

    // T3.14-3: the offer is made on every run; a second import stores nothing new.
    [Fact]
    public async Task FR23_InitAgain_OffersAgain_AndASecondImportStoresNothingNew()
    {
        repository.WriteHistoryTranscript(HistorySession);
        Init(terminal: true, answer: "y\n");
        var dump = await repository.DumpAsync();

        var (exitCode, stdout, _) = Init(terminal: true, answer: "y\n");

        Assert.Equal(0, exitCode);
        Assert.Contains(Question + "tenet: synced: 0 session(s) with new transcript lines, 0 new commit(s) recorded.\n", stdout, StringComparison.Ordinal);
        Assert.Contains("tenet: history: 0 transcript(s) imported, 0 commit(s)", stdout, StringComparison.Ordinal);
        Assert.Equal(dump, await repository.DumpAsync());
    }

    // T3.14-3: the learn line comes last, and only when the user config names a provider other than none.
    [Fact]
    public void Init_WithAProviderSet_PrintsTheLearnCommandLast()
    {
        UserConfig(OllamaConfig);

        var (exitCode, stdout, _) = Init(terminal: false, answer: "");

        Assert.Equal(0, exitCode);
        Assert.EndsWith(SyncHistoryLine + LearnLine, stdout, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("version: 1\nllm:\n  provider: none\n")]
    [InlineData("version: 1\nllm:\n  provider: bogus\n")]
    [InlineData(null)]
    public void Init_WithoutAProviderSet_DoesNotPrintTheLearnCommand(string? userConfig)
    {
        if (userConfig is not null)
        {
            UserConfig(userConfig);
        }

        var (exitCode, stdout, _) = Init(terminal: false, answer: "");

        Assert.True(exitCode is 0 or 1, stdout);
        Assert.DoesNotContain("tenet learn", stdout, StringComparison.Ordinal);
    }

    // T3.14-2: Ctrl-C during the import stops only the import: its failure is printed and init goes on to its end.
    [Fact]
    public async Task Init_CtrlCDuringTheImport_StopsOnlyTheImport()
    {
        UserConfig(OllamaConfig);
        using var cancel = new CancellationTokenSource();
        using var input = new StringReader("y\n");
        using var stdout = new StringWriter { NewLine = "\n" };
        using var stderr = new StringWriter { NewLine = "\n" };
        var offer = new DayOneOffer(input, stdout, stderr, isTerminal: true, new YamlUserConfig(UserConfigFile), async token =>
        {
            await cancel.CancelAsync();
            token.ThrowIfCancellationRequested();
            return Result<IReadOnlyList<string>>.Success([]);
        });

        await offer.RunAsync(cancel.Token);

        Assert.Equal("tenet: history import failed: it was cancelled; run tenet sync --history later\n", stderr.ToString());
        Assert.Equal(Question + LearnLine, stdout.ToString());
    }

    // T3.14-4: when init itself fails (1: something could not be written; 2: invalid repo config) there is no offer and
    // no learn line, nothing is imported, and init's exit code is kept.
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void FR23_Init_WhenInitFails_MakesNoOffer_AndKeepsItsExitCode(int expectedExitCode)
    {
        UserConfig(OllamaConfig);
        repository.WriteHistoryTranscript(HistorySession);
        if (expectedExitCode == 1)
        {
            Directory.CreateDirectory(Path.Combine(repository.Root, "CLAUDE.md"));
        }
        else
        {
            Directory.CreateDirectory(Path.Combine(repository.Root, ".tenet"));
            File.WriteAllText(Path.Combine(repository.Root, ".tenet", "config.yml"), "version: 99\n");
        }

        var (exitCode, stdout, _) = Init(terminal: true, answer: "y\n");

        Assert.Equal(expectedExitCode, exitCode);
        Assert.DoesNotContain(Question, stdout, StringComparison.Ordinal);
        Assert.DoesNotContain(SyncHistoryLine, stdout, StringComparison.Ordinal);
        Assert.DoesNotContain(LearnLine, stdout, StringComparison.Ordinal);
        Assert.False(File.Exists(repository.DatabasePath));
    }

    // T3.14-5: Ctrl-C while the question waits is No: nothing is imported and the remaining notes are printed.
    [Fact]
    public async Task FR23_Init_CtrlCAtTheQuestion_IsNo_AndPrintsTheRemainingNotes()
    {
        UserConfig(OllamaConfig);
        using var cancel = new CancellationTokenSource();
        using var input = new CtrlCReader(cancel);
        using var stdout = new StringWriter { NewLine = "\n" };
        using var stderr = new StringWriter { NewLine = "\n" };
        var imported = false;
        var offer = new DayOneOffer(input, stdout, stderr, isTerminal: true, new YamlUserConfig(UserConfigFile), _ =>
        {
            imported = true;
            return Task.FromResult(Result<IReadOnlyList<string>>.Success([]));
        });

        await offer.RunAsync(cancel.Token);

        Assert.False(imported);
        Assert.Equal("", stderr.ToString());
        Assert.Equal(Question + LearnLine, stdout.ToString());
    }

    private string UserConfigFile => Path.Combine(configFolder, "tenet", "config.yml");

    private void UserConfig(string yaml)
    {
        Directory.CreateDirectory(Path.Combine(configFolder, "tenet"));
        File.WriteAllText(UserConfigFile, yaml);
    }

    private (int ExitCode, string Stdout, string Stderr) Init(bool terminal, string answer)
    {
        using var stdout = new StringWriter { NewLine = "\n" };
        using var stderr = new StringWriter { NewLine = "\n" };
        var folders = new ConfigFolders(OperatingSystem.IsWindows(), configFolder, configFolder, configFolder);
        var environment = new CliEnvironment(stdout, stderr, repository.Root, folders, new ClaudeHome(repository.ClaudeFolder, null))
        {
            Input = new StringReader(answer),
            IsTerminal = terminal,
        };
        var exitCode = CompositionRoot.Run(["init"], environment);
        return (exitCode, stdout.ToString(), stderr.ToString());
    }

    // A terminal where the developer presses Ctrl-C while Tenet waits for the answer.
    private sealed class CtrlCReader(CancellationTokenSource cancel) : TextReader
    {
        public override async ValueTask<string?> ReadLineAsync(CancellationToken cancellationToken)
        {
            await cancel.CancelAsync();
            cancellationToken.ThrowIfCancellationRequested();
            return null;
        }
    }
}
