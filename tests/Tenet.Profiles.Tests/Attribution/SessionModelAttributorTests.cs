using Tenet.Core.Domain;
using Tenet.Core.Profiles;
using Tenet.Profiles.Attribution;

namespace Tenet.Profiles.Tests.Attribution;

/// <summary>SPEC.md §7.9: in an agent hook a violation belongs to the session's current model.</summary>
public sealed class SessionModelAttributorTests : IModelAttributorContractTests
{
    [Fact]
    public async Task FR13_TheSessionsModel_IsTheModel() =>
        Assert.Equal(
            "claude-opus-5-5",
            (await CreateAttributor().AttributeAsync(Input("src/a.ts", "let total = 0;", "claude-opus-5-5"), Token)).Value);

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public async Task FR13_ASessionModelThatNamesNone_IsUnknown(string sessionModel) =>
        Assert.Equal(
            ModelName.Unknown,
            (await CreateAttributor().AttributeAsync(Input("src/a.ts", "let total = 0;", sessionModel), Token)).Value);

    /// <inheritdoc />
    protected override IModelAttributor CreateAttributor() => new SessionModelAttributor();
}
