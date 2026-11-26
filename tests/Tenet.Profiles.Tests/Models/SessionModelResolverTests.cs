using Tenet.Core.Domain;
using Tenet.Core.Hooks;
using Tenet.Core.Profiles;
using Tenet.Profiles.Models;

namespace Tenet.Profiles.Tests.Models;

/// <summary>The order of SPEC.md §7.9 (owner decision 2026-11-26, T1.12), with the steps in their shipped order.</summary>
public sealed class SessionModelResolverTests
{
    private const string Payload = "payload-model";
    private const string Ingested = "ingested-model";
    private const string Stored = "stored-model";

    private static SessionModelResolver Resolver { get; } = new(ModelResolutionSteps.InSpecOrder());

    [Fact]
    public void FR13_ModelSwitchPayload_BeatsTheTranscriptAndTheStoredModel() =>
        Assert.Equal(Payload, Resolver.Resolve(new ModelResolutionInput(HookEvent.ModelSwitch, Payload, Ingested, Stored)));

    [Fact]
    public void FR13_SessionStartPayload_BeatsTheTranscriptAndTheStoredModel() =>
        Assert.Equal(Payload, Resolver.Resolve(new ModelResolutionInput(HookEvent.SessionStart, Payload, Ingested, Stored)));

    [Fact]
    public void FR13_SessionStartWithoutAModel_FollowsTheTranscript() =>
        Assert.Equal(Ingested, Resolver.Resolve(new ModelResolutionInput(HookEvent.SessionStart, null, Ingested, Stored)));

    // Steps 1 and 2 apply only within the call that carries the payload: a later call follows the transcript.
    [Theory]
    [InlineData(HookEvent.PostToolUse)]
    [InlineData(HookEvent.Stop)]
    public void FR13_PayloadModelInAnotherEvent_IsNotUsed(HookEvent hookEvent) =>
        Assert.Equal(Ingested, Resolver.Resolve(new ModelResolutionInput(hookEvent, Payload, Ingested, Stored)));

    // A resume or an unseen /model switch shows up at the next assistant line, overriding the stored model.
    [Fact]
    public void FR13_IngestedModel_OverridesTheStoredModel() =>
        Assert.Equal(Ingested, Resolver.Resolve(new ModelResolutionInput(HookEvent.PostToolUse, null, Ingested, Stored)));

    [Fact]
    public void FR13_NothingIngested_KeepsTheStoredModel() =>
        Assert.Equal(Stored, Resolver.Resolve(new ModelResolutionInput(HookEvent.PostToolUse, null, null, Stored)));

    [Theory]
    [InlineData(HookEvent.SessionStart)]
    [InlineData(HookEvent.ModelSwitch)]
    [InlineData(HookEvent.PostToolUse)]
    public void FR13_NoSourceNamesAModel_IsUnknown(HookEvent hookEvent) =>
        Assert.Equal(ModelName.Unknown, Resolver.Resolve(new ModelResolutionInput(hookEvent, " ", "", null)));

    [Fact]
    public void FR13_StepsInSpecOrder_AreTheFourStepsOfSpec79() =>
        Assert.Equal(
            [typeof(ModelSwitchPayloadModel), typeof(SessionStartPayloadModel), typeof(IngestedTranscriptModel), typeof(StoredSessionModel)],
            ModelResolutionSteps.InSpecOrder().Select(step => step.GetType()));

    [Fact]
    public void Steps_AreTriedInTheOrderGiven()
    {
        var resolver = new SessionModelResolver([new StoredSessionModel(), new IngestedTranscriptModel()]);

        Assert.Equal(Stored, resolver.Resolve(new ModelResolutionInput(HookEvent.PostToolUse, null, Ingested, Stored)));
    }

    [Fact]
    public void NoSteps_IsUnknown() =>
        Assert.Equal(ModelName.Unknown, new SessionModelResolver([]).Resolve(new ModelResolutionInput(HookEvent.Stop, null, Ingested, Stored)));

    [Fact]
    public void NullArguments_AreBugs_AndThrow()
    {
        Assert.Throws<ArgumentNullException>(() => new SessionModelResolver(null!));
        Assert.Throws<ArgumentNullException>(() => Resolver.Resolve(null!));
    }
}
