using Tenet.Cli.Init;
using Tenet.Cli.Tests.Capture;
using Tenet.Cli.Tests.Init;
using Tenet.Core.Redaction;
using Tenet.Core.Results;
using Tenet.Core.Storage;
using Tenet.Core.Time;
using Tenet.Handoff.Writer;

namespace Tenet.Cli.Tests.Handoff;

// SPEC.md §5.7, §7.10 (DECISIONS W4-f T5.4-3), R-SEC-6: the HANDOFF.md writer over real files and GuardedFiles. A
// repository can make .tenet a junction or link to another tool's folder; the writer must not write through it. Runs on
// every operating system (a junction needs no rights on Windows).
[Trait("Category", "Integration")]
public sealed class HandoffWriterFileTests : IDisposable
{
    private readonly CaptureRepository repository = CaptureRepository.Create();
    private readonly string other = Directory.CreateTempSubdirectory("tenet-tests-handoff-root-").FullName;
    private readonly string outside = Directory.CreateTempSubdirectory("tenet-tests-handoff-outside-").FullName;

    public void Dispose()
    {
        repository.Dispose();
        var link = Path.Combine(other, ".tenet");
        if (Directory.Exists(link))
        {
            Directory.Delete(link);
        }

        Directory.Delete(other, recursive: true);
        Directory.Delete(outside, recursive: true);
    }

    [Fact]
    public async Task FR14_ALinkedTenetFolder_IsRefused_AndNothingIsWrittenOutside()
    {
        repository.WriteFixtureTranscript("todo-write.jsonl");
        Assert.Equal(0, repository.Hook("claude-code", "post-tool-use", repository.Payload("PostToolUse")).ExitCode);
        TestLinks.Directory(Path.Combine(other, ".tenet"), outside);
        var connections = repository.Connections;
        var writer = new HandoffWriter(
            other, new SqliteHandoffStore(connections), new SqliteSessionStore(connections), new GuardedFiles(), Redactor.Create([]).Value, new SystemClock());

        var written = await writer.WriteAsync(CaptureRepository.Token);

        Assert.Equal(ErrorCode.PathIsLink, written.Error.Code);
        Assert.Empty(Directory.GetFileSystemEntries(outside));
    }
}
