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
    public void NothingToReport_ExitsZero_WithNoOutput()
    {
        var output = CreateAdapter().WriteResponse(HookResponse.Nothing);

        Assert.Equal(new HookOutput(0, "", ""), output);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Violations_GoToTheModelChannel_Unchanged_WithTheToolsExitCode(bool block)
    {
        const string Message = "tenet: 1 rule broken\n[no-var] src/sum.ts:1\n  Use let or const instead of var.\n";

        var output = CreateAdapter().WriteResponse(HookResponse.Violations(Message, block));

        Assert.Equal(ExpectedViolationExitCode(block), output.ExitCode);
        // Exactly the rendered message: the adapter adds nothing, so it cannot add a "tenet wrong" line (SPEC.md §4.3).
        Assert.Equal(Message, ModelChannelOf(output));
    }

    [Fact]
    public void FR11_ViolationOutput_HasNoTenetWrongLine()
    {
        var output = CreateAdapter().WriteResponse(HookResponse.Violations("tenet: 1 rule broken\n", hasBlockModeViolation: true));

        Assert.DoesNotContain("tenet wrong", output.StandardOutput + output.StandardError, StringComparison.Ordinal);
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

    /// <summary>The exit code the tool needs for warn-mode (or, with <paramref name="block"/>, block-mode) violations.</summary>
    protected abstract int ExpectedViolationExitCode(bool block);

    /// <summary>The part of the output the tool shows to the model (at pre-commit, to the developer).</summary>
    protected abstract string ModelChannelOf(HookOutput output);

    /// <summary>A valid payload for the event word <paramref name="hookEvent"/>.</summary>
    protected abstract Stream ValidPayload(string hookEvent);

    /// <summary>Creates the adapter under test.</summary>
    protected abstract IHookAdapter CreateAdapter();
}
