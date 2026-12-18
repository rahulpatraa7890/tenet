using Tenet.Cli.Doctor;
using Tenet.Core.Doctor;
using Tenet.Core.Domain;
using Tenet.Core.Git;
using Tenet.Core.Results;

namespace Tenet.Cli.Tests.Doctor;

// SPEC.md §7.14: git found and version ≥ 2.45 (§7.13), with a fix hint when not.
public sealed class GitDiagnosticTests
{
    public static TheoryData<int, int, int, DiagnosticStatus> Versions => new()
    {
        { 2, 44, 9, DiagnosticStatus.Fail },
        { 2, 45, 0, DiagnosticStatus.Ok },
        { 2, 54, 0, DiagnosticStatus.Ok },
        { 1, 99, 0, DiagnosticStatus.Fail },
    };

    [Theory]
    [MemberData(nameof(Versions))]
    public async Task FR20_GitVersion_IsComparedWith_2_45(int major, int minor, int patch, DiagnosticStatus expected)
    {
        var result = await new GitDiagnostic(new VersionOnlyGit(Result<Version>.Success(new Version(major, minor, patch))))
            .RunAsync(TestContext.Current.CancellationToken);

        Assert.Equal(expected, result.Status);
        if (expected == DiagnosticStatus.Fail)
        {
            Assert.Contains("2.45", result.FixHint, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(ErrorCode.ProcessStartFailed, "git was not found.")]
    [InlineData(ErrorCode.GitTooOld, "older than 2.45")]
    public async Task FR20_GitMissingOrTooOldForTheSafeOptions_Fails(ErrorCode code, string expected)
    {
        var git = new VersionOnlyGit(Result<Version>.Failure(new Error(code, "git does not know --no-lazy-fetch, so it is older than 2.45.")));

        var result = await new GitDiagnostic(git).RunAsync(TestContext.Current.CancellationToken);

        Assert.Equal(DiagnosticStatus.Fail, result.Status);
        Assert.Contains(expected, result.Message, StringComparison.Ordinal);
        Assert.Contains("PATH", result.FixHint, StringComparison.Ordinal);
    }

    // Only the version is asked for; any other git call would be a bug in the check.
    private sealed class VersionOnlyGit(Result<Version> version) : IGitClient
    {
        public Task<Result<Version>> VersionAsync(CancellationToken cancellationToken) => Task.FromResult(version);

        public Task<Result<IReadOnlyList<Commit>>> LogAsync(string revision, int maxCount, CancellationToken cancellationToken) =>
            throw new InvalidOperationException();

        public Task<Result<IReadOnlyList<Commit>>> LogAsync(string revision, DateTimeOffset since, CancellationToken cancellationToken) =>
            throw new InvalidOperationException();

        public Task<Result<string>> ShowFileAsync(string revision, string path, int maxOutputBytes, CancellationToken cancellationToken) =>
            throw new InvalidOperationException();

        public Task<Result<IReadOnlyList<DiffHunk>>> DiffAsync(int maxOutputBytes, CancellationToken cancellationToken) => throw new InvalidOperationException();

        public Task<Result<IReadOnlyList<DiffHunk>>> StagedDiffAsync(int maxOutputBytes, CancellationToken cancellationToken) => throw new InvalidOperationException();

        public Task<Result<GitHooksLocation>> HooksLocationAsync(CancellationToken cancellationToken) => throw new InvalidOperationException();

        public Task<Result<bool>> HasHeadCommitAsync(CancellationToken cancellationToken) => throw new InvalidOperationException();

        public Task<Result<string?>> UserNameAsync(CancellationToken cancellationToken) => throw new InvalidOperationException("Not used here.");
    }
}
