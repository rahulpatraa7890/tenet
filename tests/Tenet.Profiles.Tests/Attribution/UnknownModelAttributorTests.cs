using Tenet.Core.Domain;
using Tenet.Core.Profiles;
using Tenet.Profiles.Attribution;

namespace Tenet.Profiles.Tests.Attribution;

/// <summary>SPEC.md §7.9 and DECISIONS W4-f T5.1-3: in CI the model is always <c>unknown</c>.</summary>
public sealed class UnknownModelAttributorTests : IModelAttributorContractTests
{
    [Fact]
    public async Task FR13_EvenWithASessionModelAndALine_IsUnknown() =>
        Assert.Equal(
            ModelName.Unknown,
            (await CreateAttributor().AttributeAsync(Input("src/a.ts", "let total = 0;", "claude-opus-5-5"), Token)).Value);

    /// <inheritdoc />
    protected override IModelAttributor CreateAttributor() => new UnknownModelAttributor();
}
