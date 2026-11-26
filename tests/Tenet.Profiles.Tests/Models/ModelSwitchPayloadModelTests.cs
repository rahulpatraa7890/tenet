using Tenet.Core.Hooks;
using Tenet.Core.Profiles;
using Tenet.Profiles.Models;

namespace Tenet.Profiles.Tests.Models;

/// <summary>SPEC.md §7.9 step 1: the model a <c>model-switch</c> payload names, only in that call.</summary>
public sealed class ModelSwitchPayloadModelTests : IModelResolverContractTests
{
    /// <summary>Events other than a model switch.</summary>
    public static TheoryData<HookEvent> OtherEvents => [.. Enum.GetValues<HookEvent>().Where(e => e != HookEvent.ModelSwitch)];

    /// <inheritdoc />
    protected override HookEvent EventItAppliesIn => HookEvent.ModelSwitch;

    [Theory]
    [MemberData(nameof(OtherEvents))]
    public void FR13_PayloadModelOfAnotherEvent_Passes(HookEvent hookEvent) =>
        Assert.Null(CreateResolver().Resolve(new ModelResolutionInput(hookEvent, "claude-opus-5-5", null, null)));

    /// <inheritdoc />
    protected override ModelResolutionInput WithOwnSource(HookEvent hookEvent, string? model) => new(hookEvent, model, null, null);

    /// <inheritdoc />
    protected override IModelResolver CreateResolver() => new ModelSwitchPayloadModel();
}
