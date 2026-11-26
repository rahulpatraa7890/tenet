using Tenet.Core.Hooks;
using Tenet.Core.Profiles;
using Tenet.Profiles.Models;

namespace Tenet.Profiles.Tests.Models;

/// <summary>SPEC.md §7.9 step 4: the model already stored on the session, in any event.</summary>
public sealed class StoredSessionModelTests : IModelResolverContractTests
{
    /// <inheritdoc />
    protected override HookEvent EventItAppliesIn => HookEvent.Stop;

    [Theory]
    [MemberData(nameof(AllEvents))]
    public void FR13_AppliesInEveryEvent(HookEvent hookEvent) =>
        Assert.Equal("claude-haiku-5-5", CreateResolver().Resolve(new ModelResolutionInput(hookEvent, null, null, "claude-haiku-5-5")));

    /// <inheritdoc />
    protected override ModelResolutionInput WithOwnSource(HookEvent hookEvent, string? model) => new(hookEvent, null, null, model);

    /// <inheritdoc />
    protected override IModelResolver CreateResolver() => new StoredSessionModel();
}
