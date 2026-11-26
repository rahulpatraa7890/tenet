using Tenet.Core.Hooks;
using Tenet.Core.Profiles;
using Tenet.Profiles.Models;

namespace Tenet.Profiles.Tests.Models;

/// <summary>SPEC.md §7.9 step 2: the model a <c>session-start</c> payload names, when present, only in that call.</summary>
public sealed class SessionStartPayloadModelTests : IModelResolverContractTests
{
    /// <summary>Events other than a session start.</summary>
    public static TheoryData<HookEvent> OtherEvents => [.. Enum.GetValues<HookEvent>().Where(e => e != HookEvent.SessionStart)];

    /// <inheritdoc />
    protected override HookEvent EventItAppliesIn => HookEvent.SessionStart;

    [Theory]
    [MemberData(nameof(OtherEvents))]
    public void FR13_PayloadModelOfAnotherEvent_Passes(HookEvent hookEvent) =>
        Assert.Null(CreateResolver().Resolve(new ModelResolutionInput(hookEvent, "claude-opus-5-5", null, null)));

    /// <inheritdoc />
    protected override ModelResolutionInput WithOwnSource(HookEvent hookEvent, string? model) => new(hookEvent, model, null, null);

    /// <inheritdoc />
    protected override IModelResolver CreateResolver() => new SessionStartPayloadModel();
}
