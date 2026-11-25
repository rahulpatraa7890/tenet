using Tenet.Capture.ClaudeCode;
using Tenet.Core.Capture;
using Tenet.Core.Domain;

namespace Tenet.Capture.Tests.ClaudeCode;

/// <summary>Runs the shared parser contract (R-SOLID-L) against <see cref="ClaudeCodeTranscriptParser"/>.</summary>
public sealed class ClaudeCodeTranscriptParserContractTests : ITranscriptParserContractTests
{
    protected override AiTool ExpectedTool => AiTool.ClaudeCode;

    protected override string ValidLine =>
        """{"type":"user","message":{"role":"user","content":"Never use var."},"uuid":"u-1","timestamp":"2026-11-25T10:00:00.000Z"}""";

    protected override string OtherValidLine =>
        """{"type":"assistant","message":{"model":"claude-haiku-5-5","role":"assistant","content":[{"type":"text","text":"Understood: let or const only."}]},"uuid":"a-1","timestamp":"2026-11-25T10:00:01.000Z"}""";

    protected override string ValidLineWithUnknownFields =>
        """{"type":"user","newField":[1,{"a":null}],"message":{"role":"user","content":"Never use var.","newMessageField":"x"},"uuid":"u-1","timestamp":"2026-11-25T10:00:00.000Z","version":"9.9.9"}""";

    protected override string UnknownKindLine =>
        """{"type":"hologram","uuid":"h-1","timestamp":"2026-11-25T10:00:00.500Z","message":{"content":"not for us"}}""";

    protected override ITranscriptParser CreateParser() => new ClaudeCodeTranscriptParser();
}
