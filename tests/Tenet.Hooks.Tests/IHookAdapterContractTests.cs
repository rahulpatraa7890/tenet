using Tenet.Core.Hooks;
using Tenet.Core.Results;

namespace Tenet.Hooks.Tests;

/// <summary>
/// The behaviour every <see cref="IHookAdapter"/> must have (R-SOLID-L, R-TEST-3; SPEC.md §3.2, §4.2). Each adapter's
/// test class derives from this one and states its tool's exit codes and its "tell the model" channel.
/// </summary>
public abstract class IHookAdapterContractTests
{
    /// <summary>Event words no adapter handles: empty, unknown, a known word in the wrong case, a payload's own name.</summary>
    public static TheoryData<string> UnknownEvents => ["", "no-such-event", "STOP", "POST-COMMIT", "PostToolUse", " stop"];

    /// <summary>The tool word the adapter answers to.</summary>
    protected abstract string ExpectedTool { get; }

    /// <summary>Every event word the adapter handles, with the event it means.</summary>
    protected abstract IReadOnlyDictionary<string, HookEvent> Events { get; }

    /// <summary>The exit code with which the adapter fails open: one the tool never treats as "block".</summary>
    protected abstract int ExpectedFailOpenExitCode { get; }

    /// <summary>The events at which the tool shows violations (SPEC.md §4.2); at every other event they are not shown.</summary>
    protected abstract IReadOnlySet<HookEvent> ReportingEvents { get; }

    /// <summary>The events at which the tool can deny the tool call about to run (SPEC.md §3.2); none for most tools.</summary>
    protected abstract IReadOnlySet<HookEvent> DenyingEvents { get; }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void Tool_IsTheToolWordOfTheHookCommand() => Assert.Equal(ExpectedTool, CreateAdapter().Tool);

    [Fact]
    public void Events_AreNotEmpty() => Assert.NotEmpty(Events);

    [Fact]
    public async Task EveryEventWord_ReadsToARequestOfItsEvent()
    {
        var adapter = CreateAdapter();

        foreach (var (word, expected) in Events)
        {
            using var payload = ValidPayload(word);
            var result = await adapter.ReadRequestAsync(word, payload, WorkingDirectory(), Token);

            Assert.True(result.IsSuccess, $"'{word}': {(result.IsSuccess ? "" : result.Error.Message)}");
            Assert.Equal(expected, result.Value.Event);
        }
    }

    [Theory]
    [MemberData(nameof(UnknownEvents))]
    public async Task UnknownEventWord_IsAnExpectedFailure(string hookEvent)
    {
        using var payload = ValidPayload(Events.Keys.First());

        var result = await CreateAdapter().ReadRequestAsync(hookEvent, payload, WorkingDirectory(), Token);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.HookEventUnknown, result.Error.Code);
    }

    [Fact]
    public async Task NothingToReport_ExitsZero_WithNoOutput_ForEveryEvent()
    {
        foreach (var request in await RequestsAsync(Events.Keys))
        {
            Assert.Equal(new HookOutput(0, "", ""), CreateAdapter().WriteResponse(request, HookResponse.Nothing));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Violations_AtAReportingEvent_GoToTheModelChannel_Unchanged_WithTheToolsExitCode(bool block)
    {
        const string Message = "tenet: 1 rule broken\n[no-var] src/sum.ts:1\n  Use let or const instead of var.\n";

        foreach (var request in await RequestsAsync(ReportingEventWords()))
        {
            var output = CreateAdapter().WriteResponse(request, HookResponse.Violations(Message, block));

            Assert.Equal(ExpectedViolationExitCode(block), output.ExitCode);
            // Exactly the rendered message: the adapter adds nothing, so it cannot add a "tenet wrong" line (SPEC.md §4.3).
            Assert.Equal(Message, ModelChannelOf(output));
        }
    }

    // SPEC.md §4.2: an event that does not report violations never shows them or blocks with them, whatever it is given.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Violations_AtAnyOtherEvent_ExitZero_WithNoOutput(bool block)
    {
        var others = Events.Where(pair => !ReportingEvents.Contains(pair.Value)).Select(pair => pair.Key).ToList();

        foreach (var request in await RequestsAsync(others))
        {
            var output = CreateAdapter().WriteResponse(request, HookResponse.Violations("tenet: 1 rule broken\n", block));

            Assert.Equal(new HookOutput(0, "", ""), output);
        }
    }

    // SPEC.md §3.2, §7.16: a denial is written only where the tool can deny a tool call; anywhere else it never blocks.
    [Fact]
    public async Task Denial_AtAnEventThatCannotDeny_ExitsZero_WithNoOutput()
    {
        var others = Events.Where(pair => !DenyingEvents.Contains(pair.Value)).Select(pair => pair.Key).ToList();

        foreach (var request in await RequestsAsync(others))
        {
            Assert.Equal(new HookOutput(0, "", ""), CreateAdapter().WriteResponse(request, HookResponse.Deny("tenet: do not skip hooks.")));
        }
    }

    // A denial never uses the tool's "tell the model" exit code for violations, and never fails: it is a normal answer.
    [Fact]
    public async Task Denial_AtADenyingEvent_ExitsZero_WithTheReasonOnStdout()
    {
        var words = Events.Where(pair => DenyingEvents.Contains(pair.Value)).Select(pair => pair.Key).ToList();

        foreach (var request in await RequestsAsync(words))
        {
            var output = CreateAdapter().WriteResponse(request, HookResponse.Deny("tenet: do not skip hooks."));

            Assert.Equal(0, output.ExitCode);
            Assert.Contains("tenet: do not skip hooks.", output.StandardOutput, StringComparison.Ordinal);
            Assert.Equal("", output.StandardError);
        }
    }

    [Fact]
    public void DenyingEvents_AreSomeOfTheAdaptersEvents() => Assert.All(DenyingEvents, denying => Assert.Contains(denying, Events.Values));

    [Fact]
    public void ReportingEvents_AreSomeOfTheAdaptersEvents()
    {
        Assert.NotEmpty(ReportingEvents);
        Assert.All(ReportingEvents, reporting => Assert.Contains(reporting, Events.Values));
    }

    [Fact]
    public async Task FR11_ViolationOutput_HasNoTenetWrongLine()
    {
        foreach (var request in await RequestsAsync(Events.Keys))
        {
            var output = CreateAdapter().WriteResponse(request, HookResponse.Violations("tenet: 1 rule broken\n", hasBlockModeViolation: true));

            Assert.DoesNotContain("tenet wrong", output.StandardOutput + output.StandardError, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void FailOpen_NeverBlocks_AndShowsTheWarningOnStderr()
    {
        var output = CreateAdapter().FailOpen("tenet: hook skipped: something went wrong.");

        Assert.Equal(ExpectedFailOpenExitCode, output.ExitCode);
        Assert.Equal("", output.StandardOutput);
        Assert.Equal("tenet: hook skipped: something went wrong.\n", output.StandardError);
    }

    [Theory]
    [InlineData("tenet: line one\nline two")]
    [InlineData("tenet: line one\r\nline two\r")]
    public void FailOpen_WarningIsAlwaysOneLine(string warning)
    {
        var stderr = CreateAdapter().FailOpen(warning).StandardError;

        Assert.EndsWith("\n", stderr, StringComparison.Ordinal);
        Assert.DoesNotContain('\n', stderr[..^1]);
        Assert.DoesNotContain('\r', stderr);
        Assert.StartsWith("tenet: line one", stderr, StringComparison.Ordinal);
    }

    /// <summary>A working directory that exists on every OS and is not the real home folder (R-TEST-4).</summary>
    protected static string WorkingDirectory() => Path.GetTempPath();

    private List<string> ReportingEventWords() =>
        [.. Events.Where(pair => ReportingEvents.Contains(pair.Value)).Select(pair => pair.Key)];

    /// <summary>The request the adapter reads for each event word, from its valid payload.</summary>
    private async Task<List<HookRequest>> RequestsAsync(IEnumerable<string> words)
    {
        var adapter = CreateAdapter();
        var requests = new List<HookRequest>();
        foreach (var word in words)
        {
            using var payload = ValidPayload(word);
            requests.Add((await adapter.ReadRequestAsync(word, payload, WorkingDirectory(), Token)).Value);
        }

        return requests;
    }

    /// <summary>The exit code the tool needs for warn-mode (or, with <paramref name="block"/>, block-mode) violations.</summary>
    protected abstract int ExpectedViolationExitCode(bool block);

    /// <summary>The part of the output the tool shows to the model (at pre-commit, to the developer).</summary>
    protected abstract string ModelChannelOf(HookOutput output);

    /// <summary>A valid payload for the event word <paramref name="hookEvent"/>.</summary>
    protected abstract Stream ValidPayload(string hookEvent);

    /// <summary>Creates the adapter under test.</summary>
    protected abstract IHookAdapter CreateAdapter();
}
