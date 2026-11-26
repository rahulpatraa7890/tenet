using Tenet.Core.Hooks;
using Tenet.Core.Profiles;

namespace Tenet.Profiles.Tests.Models;

/// <summary>
/// The behaviour every <see cref="IModelResolver"/> step must have (R-SOLID-L, R-TEST-3; SPEC.md §7.9): it names a
/// model only from its own source, and passes (null) when that source names none.
/// </summary>
public abstract class IModelResolverContractTests
{
    /// <summary>Every hook event a call can carry.</summary>
    public static TheoryData<HookEvent> AllEvents => [.. Enum.GetValues<HookEvent>()];

    /// <summary>The event in which this step's source applies.</summary>
    protected abstract HookEvent EventItAppliesIn { get; }

    [Theory]
    [MemberData(nameof(AllEvents))]
    public void FR13_InputWithNoModelAnywhere_Passes(HookEvent hookEvent) =>
        Assert.Null(CreateResolver().Resolve(new ModelResolutionInput(hookEvent, null, null, null)));

    // Values that name no model.
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("\t")]
    public void FR13_OwnSourceWithoutAModel_Passes(string? model) =>
        Assert.Null(CreateResolver().Resolve(WithOwnSource(EventItAppliesIn, model)));

    [Fact]
    public void FR13_OwnSourceWithAModel_NamesItUnchanged() =>
        Assert.Equal(" claude-opus-5-5 ", CreateResolver().Resolve(WithOwnSource(EventItAppliesIn, " claude-opus-5-5 ")));

    [Fact]
    public void NullInput_IsABug_AndThrows() =>
        Assert.Throws<ArgumentNullException>(() => CreateResolver().Resolve(null!));

    /// <summary>The input with <paramref name="model"/> in this step's own source, and nothing in any other.</summary>
    protected abstract ModelResolutionInput WithOwnSource(HookEvent hookEvent, string? model);

    /// <summary>Creates the step under test.</summary>
    protected abstract IModelResolver CreateResolver();
}
