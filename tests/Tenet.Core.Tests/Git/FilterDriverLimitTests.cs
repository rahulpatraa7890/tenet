using System.Text;
using Tenet.Core.Git;
using Tenet.Core.Processes;
using Tenet.Core.Results;

namespace Tenet.Core.Tests.Git;

// FR-19, SPEC.md §7.13: a filter driver can be blanked only if its name survives the trip back to git in argv. A name
// outside [A-Za-z0-9._-], longer than 128 characters, or more than 64 drivers in all, makes every call refuse to run
// (fail closed), read from git's raw config bytes.
public sealed class FilterDriverLimitTests
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "tenet-filter-limit-root");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public static TheoryData<string> AllowedNames => ["evil", "a.b_c-D9", new string('x', 128)];

    [Theory]
    [MemberData(nameof(AllowedNames))]
    public async Task AllowedName_IsBlankedAndGitRuns(string name)
    {
        var runner = AnsweringConfig(Entry(name));

        var result = await Client(runner).DiffAsync(1 << 24, Token);

        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.Message);
        Assert.Contains($"filter.{name}.clean=", runner.Requests[1].Arguments);
    }

    [Fact]
    public async Task FR19_NameThatIsNotUtf8_IsRefused()
    {
        byte[] entry = [.. "filter."u8, 0xE9, .. "vil.clean\n/x/marker.sh\0"u8];

        await AssertRefusedAsync(AnsweringConfig(entry));
    }

    // git config lists the whole config (a regex cannot match a key that is not UTF-8 in a UTF-8 locale), so the filter
    // keys that name no filter command are skipped, whatever their name: only clean, process and smudge run programs.
    [Fact]
    public async Task FR19_FilterKeysThatAreNotACommand_AreSkipped()
    {
        byte[] entries =
        [
            .. "filter.clean\n/x/marker.sh\0"u8,
            .. "filter.e vil.required\ntrue\0"u8,
            .. "filter."u8, 0xE9, .. "vil.required\ntrue\0"u8,
            .. "filter.weird name.cleanx\n/x/marker.sh\0"u8,
            .. Entry("ok"),
        ];
        var runner = AnsweringConfig(entries);

        var result = await Client(runner).DiffAsync(1 << 24, Token);

        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.Message);
        var blanked = runner.Requests[1].Arguments.Where(argument => argument.StartsWith("filter.", StringComparison.Ordinal));
        Assert.Equal(["filter.ok.clean=", "filter.ok.process=", "filter.ok.smudge="], blanked);
    }

    // Every key that is not a filter key is skipped, also one whose key or value is not UTF-8, or that has no value;
    // the listing is read on, and the filter drivers after them are still blanked.
    [Fact]
    public async Task OtherConfigKeys_AreSkipped_EvenWhenTheyAreNotUtf8()
    {
        byte[] entries =
        [
            .. "user.name\n"u8, 0xE9, 0xFF, .. "\0"u8,
            .. "remote."u8, 0xE9, .. ".url\n/x/repo\0"u8,
            .. "core.bare\0"u8,
            .. "filters.x.clean\n/x/marker.sh\0"u8,
            .. "core.fsmonitor\nfalse\0"u8,
            .. Entry("ok"),
        ];
        var runner = AnsweringConfig(entries);

        var result = await Client(runner).DiffAsync(1 << 24, Token);

        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.Message);
        var blanked = runner.Requests[1].Arguments.Where(argument => argument.StartsWith("filter.", StringComparison.Ordinal));
        Assert.Equal(["filter.ok.clean=", "filter.ok.process=", "filter.ok.smudge="], blanked);
    }

    // The driver name is read byte by byte, so a name that is not UTF-8 is refused for every command, after a safe one.
    [Theory]
    [InlineData("clean")]
    [InlineData("process")]
    [InlineData("smudge")]
    public async Task FR19_NameThatIsNotUtf8_IsRefused_ForEveryCommand(string command)
    {
        byte[] entry = [.. "filter."u8, 0xE9, .. Encoding.ASCII.GetBytes($"vil.{command}\n/x/marker.sh\0")];

        await AssertRefusedAsync(AnsweringConfig([.. Entry("ok"), .. entry]));
    }

    [Theory]
    [InlineData("évil")]
    [InlineData("e vil")]
    [InlineData("x=y")]
    [InlineData("a/b")]
    [InlineData("tab\there")]
    public async Task FR19_NameOutsideTheAllowedCharacters_IsRefused(string name)
    {
        await AssertRefusedAsync(AnsweringConfig(Entry(name)));
    }

    [Fact]
    public async Task FR19_EmptyName_IsRefused()
    {
        await AssertRefusedAsync(AnsweringConfig(Entry(string.Empty)));
    }

    [Fact]
    public async Task FR19_NameLongerThan128Characters_IsRefused()
    {
        await AssertRefusedAsync(AnsweringConfig(Entry(new string('x', 129))));
    }

    [Fact]
    public async Task FR19_MoreThan64Drivers_AreRefused()
    {
        await AssertRefusedAsync(AnsweringConfig(Drivers(65)));
    }

    [Fact]
    public async Task SixtyFourDrivers_AreAllBlanked()
    {
        var runner = AnsweringConfig(Drivers(64));

        var result = await Client(runner).DiffAsync(1 << 24, Token);

        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.Message);
        Assert.Contains("filter.d63.smudge=", runner.Requests[1].Arguments);
    }

    // A listing whose last entry does not end in \0 was cut off (or is not git's -z format): a driver could be missing
    // from it, so the call is refused (fail closed).
    public static TheoryData<byte[]> CutOffListings()
    {
        var listings = new TheoryData<byte[]>();
        listings.Add("filter.ok.clean\n/x/marker.sh"u8.ToArray());
        listings.Add([.. Entry("ok"), .. "filter.evil.cle"u8]);
        listings.Add([.. Entry("ok"), .. "core.bare"u8]);
        return listings;
    }

    [Theory]
    [MemberData(nameof(CutOffListings))]
    public async Task FR19_AListingWhoseLastEntryIsNotEnded_IsRefused(byte[] listing)
    {
        var runner = AnsweringConfig(listing);

        var result = await Client(runner).DiffAsync(1 << 24, Token);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.GitFailed, result.Error.Code);
        Assert.Single(runner.Requests);
    }

    // An empty listing (no config at all) is complete: there is no driver to blank.
    [Fact]
    public async Task AnEmptyListing_HasNoDrivers()
    {
        var runner = AnsweringConfig([]);

        var result = await Client(runner).DiffAsync(1 << 24, Token);

        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.Message);
        Assert.DoesNotContain(runner.Requests[1].Arguments, argument => argument.StartsWith("filter.", StringComparison.Ordinal));
    }

    private static async Task AssertRefusedAsync(RecordingProcessRunner runner)
    {
        var result = await Client(runner).DiffAsync(1 << 24, Token);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.GitFailed, result.Error.Code);
        Assert.Contains("filter driver", result.Error.Message, StringComparison.Ordinal);
        Assert.Single(runner.Requests);
    }

    private static byte[] Entry(string name) => Encoding.UTF8.GetBytes($"filter.{name}.clean\n/x/marker.sh\0");

    private static byte[] Drivers(int count) =>
        [.. Enumerable.Range(0, count).SelectMany(i => Entry($"d{i}"))];

    private static GitClient Client(RecordingProcessRunner runner) => new(runner, GitLocators.Fixed(), Root);

    // The config call answers with the given raw bytes, whose text view is lossy; every other call succeeds empty.
    private static RecordingProcessRunner AnsweringConfig(byte[] configBytes) =>
        new(request => Result<ProcessOutput>.Success(request.Arguments.Contains("config")
            ? new ProcessOutput(0, Encoding.UTF8.GetString(configBytes), "") { StandardOutputBytes = configBytes }
            : new ProcessOutput(0, "", "")));
}
