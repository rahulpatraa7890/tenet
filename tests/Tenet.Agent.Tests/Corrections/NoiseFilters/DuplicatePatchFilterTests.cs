using Tenet.Agent.Corrections.NoiseFilters;

namespace Tenet.Agent.Tests.Corrections.NoiseFilters;

/// <summary>
/// <c>DuplicatePatchFilter</c>: another commit with the same <c>patch_id</c> was already scanned, so an amended or
/// rebased copy gives no second correction (SPEC.md §7.2; DECISIONS P2-3).
/// </summary>
public sealed class DuplicatePatchFilterTests
{
    private readonly DuplicatePatchFilter filter = new();

    [Fact]
    public void FR04_AHunkOfACommitWhosePatchWasAlreadyScanned_IsDropped()
    {
        var hunk = Hunks.Of(["a"], ["b"], patchAlreadyScanned: true);

        Assert.True(filter.Drops(hunk));
    }

    [Fact]
    public void FR04_AHunkOfANewPatch_IsKept()
    {
        var hunk = Hunks.Of(["a"], ["b"], patchAlreadyScanned: false);

        Assert.False(filter.Drops(hunk));
    }
}
