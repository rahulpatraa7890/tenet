using System.Text;
using Tenet.Core.Git;
using Tenet.Core.Processes;
using Tenet.Core.Results;

namespace Tenet.Core.Tests.Git;

// R-SEC-16, SPEC.md §7.13 (owner decision 2026-12-08): every git call names its standard-output limit, and a log whose
// patches are over theirs is asked for again one commit at a time (SPEC.md §7.1). The runner enforces each limit
// (SystemProcessRunnerTests); these tests check, without git, which limit each call names and what happens over it.
public sealed class GitOutputLimitTests
{
    private const int KiB = 1024;
    private const int MiB = 1024 * 1024;
    private const string ShaA = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const string ShaB = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
    private const string PatchIdA = "1111111111111111111111111111111111111111";

    private static readonly string Root = Path.Combine(Path.GetTempPath(), "tenet-output-limit-root");

    // Two commits, newest first, in GitClient's -z log format.
    private static readonly string TwoCommitLog =
        Commit(ShaB, "second") + Commit(ShaA, "first");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public static TheoryData<string, int> NamedLimits => new()
    {
        { "config -z --list", 1 * MiB },
        { "--version", 64 * KiB },
        { "config --get core.hooksPath", 64 * KiB },
        { "rev-parse --git-path", 64 * KiB },
        { "rev-parse --verify", 64 * KiB },
        { "ls-files", 1 * MiB },
        { "log -z", 16 * MiB },
        { "log -p", 64 * MiB },
        { "patch-id", 1 * MiB },
        { "rev-parse --is-shallow-repository", 64 * KiB },
        { "ls-files --others", 1 * MiB },
        { "diff --unified=0", 16 * MiB },
        { "show --end-of-options", 1 * MiB },
    };

    [Theory]
    [MemberData(nameof(NamedLimits))]
    public async Task RSec16_EachGitCall_NamesItsSpecLimit(string call, int limit)
    {
        var runner = new RecordingProcessRunner(Answer);

        await Client(runner).VersionAsync(Token);
        await Client(runner).HooksLocationAsync(Token);
        await Client(runner).HasHeadCommitAsync(Token);
        await Client(runner).LogAsync("HEAD", 2, Token);
        await new GitIndex(runner, GitLocators.Fixed(), Root).EntriesAsync([".tenet"], Token);
        await new GitIndex(runner, GitLocators.Fixed(), Root).UntrackedAsync(Token);
        await Client(runner).CommitExistsAsync("HEAD^1", Token);
        await Client(runner).IsShallowAsync(Token);
        await Client(runner).UnstagedDiffAsync(Token);
        await Client(runner).CommitDiffAsync("HEAD^1", "HEAD", Token);
        await Client(runner).ShowStagedFileAsync("a.ts", Token);

        var matching = runner.Requests.Where(request => Matches(request, call)).ToList();
        Assert.NotEmpty(matching);
        Assert.All(matching, request => Assert.Equal(limit, request.MaxOutputBytes));
    }

    // The check's diffs are limited to 16 MiB (DECISIONS W4-d T4.3 (5), T4.3-10); callers of DiffAsync and
    // StagedDiffAsync pass this value.
    [Fact]
    public void RSec16_TheCheckDiffLimit_Is16MiB() => Assert.Equal(16 * MiB, IGitChanges.MaxDiffBytes);

    // show of a file at a revision, and the working-tree and staged diffs: the caller names the limit (SPEC.md §7.13).
    [Fact]
    public async Task RSec16_ShowAndDiff_UseTheCallersLimit()
    {
        var runner = new RecordingProcessRunner(Answer);

        await Client(runner).ShowFileAsync("HEAD", "a.txt", 123, Token);
        await Client(runner).DiffAsync(456, Token);
        await Client(runner).StagedDiffAsync(789, Token);

        Assert.Equal([123, 456, 789], runner.Requests.Where(request => !Matches(request, "config -z --list")).Select(request => request.MaxOutputBytes));
    }

    // SPEC.md §7.1: the batch's patches are over the limit, so each commit is asked for on its own; the one still over it
    // is kept with no patch id and marked, the other keeps its patch id.
    [Fact]
    public async Task RSec16_PatchesOverTheLimit_AreAskedForOneCommitAtATime()
    {
        var runner = new RecordingProcessRunner(request =>
            Matches(request, "log -p") && request.Arguments.Contains("--max-count=2") ? TooLarge()
            : Matches(request, "log -p") && request.Arguments.Contains(ShaB) ? TooLarge()
            : Matches(request, "log -p") ? Output($"commit {ShaA}\n\n    first\n\ndiff --git a/f b/f\n")
            : Matches(request, "patch-id") ? Output($"{PatchIdA} {ShaA}\n")
            : Answer(request));

        var log = await Client(runner).LogAsync("HEAD", 2, Token);

        Assert.True(log.IsSuccess, log.IsSuccess ? null : log.Error.Message);
        Assert.Equal([ShaB, ShaA], log.Value.Select(commit => commit.Sha));
        Assert.Null(log.Value[0].PatchId);
        Assert.True(log.Value[0].PatchTooLarge);
        Assert.Equal(PatchIdA, log.Value[1].PatchId);
        Assert.False(log.Value[1].PatchTooLarge);
        Assert.Equal(3, runner.Requests.Count(request => Matches(request, "log -p")));
    }

    // Only "too large" is retried; any other failure of the patches fails the log as before.
    [Fact]
    public async Task RSec16_OtherPatchFailures_AreNotRetried()
    {
        var runner = new RecordingProcessRunner(request =>
            Matches(request, "log -p") ? Result<ProcessOutput>.Success(new ProcessOutput(128, "", "fatal: bad")) : Answer(request));

        var log = await Client(runner).LogAsync("HEAD", 2, Token);

        Assert.False(log.IsSuccess);
        Assert.Equal(ErrorCode.GitFailed, log.Error.Code);
        Assert.Single(runner.Requests, request => Matches(request, "log -p"));
    }

    // Metadata over its limit is a failed call (§4 handles it); nothing is recorded without its metadata.
    [Fact]
    public async Task RSec16_MetadataOverTheLimit_FailsTheLog()
    {
        var runner = new RecordingProcessRunner(request => Matches(request, "log -z") ? TooLarge() : Answer(request));

        var log = await Client(runner).LogAsync("HEAD", 2, Token);

        Assert.False(log.IsSuccess);
        Assert.Equal(ErrorCode.ProcessOutputTooLarge, log.Error.Code);
    }

    // The config listing over its 1 MiB limit fails the call (fail closed): no cut-off listing is read, and git is not run.
    [Fact]
    public async Task RSec16_ConfigListingOverTheLimit_FailsTheCall_AndNothingElseRuns()
    {
        var runner = new RecordingProcessRunner(request => Matches(request, "config -z --list") ? TooLarge() : Answer(request));

        var diff = await Client(runner).DiffAsync(1 << 24, Token);

        Assert.False(diff.IsSuccess);
        Assert.Equal(ErrorCode.ProcessOutputTooLarge, diff.Error.Code);
        Assert.Single(runner.Requests);
    }

    private static GitClient Client(RecordingProcessRunner runner) => new(runner, GitLocators.Fixed(), Root);

    private static string Commit(string sha, string message) =>
        "\0" + sha + "\0" + "2026-11-25T10:00:00+00:00\0" + "Ann\0" + message + "\n\0" + "\nf.txt\0";

    // A plausible answer for each call, so every operation runs all its commands.
    private static Result<ProcessOutput> Answer(ProcessRequest request) =>
        Matches(request, "--version") ? Output("git version 2.47.0\n")
        : Matches(request, "rev-parse --git-path") ? Output(".git/hooks\n.git\n")
        : Matches(request, "log -z") ? Output(TwoCommitLog)
        : Matches(request, "patch-id") ? Output($"{PatchIdA} {ShaA}\n")
        : Matches(request, "config --get core.hooksPath") ? Result<ProcessOutput>.Success(new ProcessOutput(1, "", ""))
        : Output("");

    private static bool Matches(ProcessRequest request, string call)
    {
        var words = call.Split(' ');
        var at = request.Arguments.ToList().IndexOf(words[0]);
        if (words[0] == "--version")
        {
            return request.Arguments[^1] == "--version";
        }

        return at >= 0 && words.Skip(1).All(word => request.Arguments.Skip(at + 1).Contains(word));
    }

    private static Result<ProcessOutput> Output(string text) =>
        Result<ProcessOutput>.Success(new ProcessOutput(0, text, "") { StandardOutputBytes = Encoding.UTF8.GetBytes(text) });

    private static Result<ProcessOutput> TooLarge() =>
        Result<ProcessOutput>.Failure(new Error(ErrorCode.ProcessOutputTooLarge, "too large"));
}
