using Tenet.Core.Domain;
using Tenet.Core.Storage;

namespace Tenet.Core.Tests.Storage;

// An enum value without a stored text would only fail when first written; the column map refuses it at construction.
public sealed class EnumColumnTests
{
    [Fact]
    public void Constructor_WithAValueMissing_Throws()
    {
        var error = Assert.Throws<ArgumentException>(() => new EnumColumn<SessionStatus>((SessionStatus.Active, "active")));

        Assert.Contains("Ended", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Constructor_WithTwoValuesSharingAText_Throws()
    {
        Assert.Throws<ArgumentException>(
            () => new EnumColumn<SessionStatus>((SessionStatus.Active, "active"), (SessionStatus.Ended, "active")));
    }

    [Fact]
    public void FromText_AnUnknownText_Throws()
    {
        var column = new EnumColumn<SessionStatus>((SessionStatus.Active, "active"), (SessionStatus.Ended, "ended"));

        Assert.Throws<InvalidOperationException>(() => column.FromText("Active"));
    }
}
