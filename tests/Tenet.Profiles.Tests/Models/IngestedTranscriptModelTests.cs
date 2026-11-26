using Tenet.Core.Hooks;
using Tenet.Core.Profiles;
using Tenet.Profiles.Models;

namespace Tenet.Profiles.Tests.Models;

/// <summary>SPEC.md §7.9 step 3: the newest main-thread model ingested in this call, in any event.</summary>
public sealed class IngestedTranscriptModelTests : IModelResolverContractTests
{
    /// <inheritdoc />
    protected override HookEvent EventItAppliesIn => HookEvent.PostToolUse;

    [Theory]
    [MemberData(nameof(AllEvents))]
    public void FR13_AppliesInEveryEvent(HookEvent hookEvent) =>
        Assert.Equal("claude-haiku-5-5", CreateResolver().Resolve(new ModelResolutionInput(hookEvent, null, "claude-haiku-5-5", null)));

    /// <inheritdoc />
    protected override ModelResolutionInput WithOwnSource(HookEvent hookEvent, string? model) => new(hookEvent, null, model, null);

    /// <inheritdoc />
    protected override IModelResolver CreateResolver() => new IngestedTranscriptModel();
}
