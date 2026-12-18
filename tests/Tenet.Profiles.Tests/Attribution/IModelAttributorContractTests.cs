using Tenet.Core.Domain;
using Tenet.Core.Profiles;
using Tenet.Core.Redaction;

namespace Tenet.Profiles.Tests.Attribution;

/// <summary>
/// The behaviour every <see cref="IModelAttributor"/> strategy must have (R-SOLID-L, R-TEST-3; SPEC.md §7.9): with
/// nothing to attribute from it names <c>unknown</c>, never an empty model, and a null input is a bug.
/// </summary>
public abstract class IModelAttributorContractTests
{
    private static readonly Redactor Redactor = Redactor.Create([]).Value;

    [Fact]
    public async Task FR13_NothingToAttributeFrom_IsUnknown()
    {
        var attributed = await CreateAttributor().AttributeAsync(Input("src/a.ts", "", null), Token);

        Assert.True(attributed.IsSuccess);
        Assert.Equal(ModelName.Unknown, attributed.Value);
    }

    [Fact]
    public async Task NullInput_IsABug_AndThrows() =>
        await Assert.ThrowsAsync<ArgumentNullException>(() => CreateAttributor().AttributeAsync(null!, Token));

    /// <summary>The token for calls in tests.</summary>
    protected static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>An input for a hit on <paramref name="line"/> of <paramref name="file"/>, both redacted.</summary>
    protected static ModelAttributionInput Input(string file, string line, string? sessionModel) =>
        new(Redactor.Redact(file), Redactor.Redact(line), sessionModel);

    /// <summary>Creates the strategy under test.</summary>
    protected abstract IModelAttributor CreateAttributor();
}
