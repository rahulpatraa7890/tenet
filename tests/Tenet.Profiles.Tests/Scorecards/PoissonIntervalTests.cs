using Tenet.Profiles.Scorecards;

namespace Tenet.Profiles.Tests.Scorecards;

// SPEC.md §7.21 (T5.6-3): the exact 95 % Poisson interval on a count. The expected values were computed separately, by
// summing the Poisson distribution with 60 decimal digits and solving for a tail of 0.025 on each side.
public sealed class PoissonIntervalTests
{
    [Theory]
    [InlineData(0, 0, 3.68887945)]
    [InlineData(1, 0.02531781, 5.57164339)]
    [InlineData(2, 0.24220928, 7.22468767)]
    [InlineData(5, 1.62348639, 11.66833208)]
    [InlineData(10, 4.79538870, 18.39035604)]
    [InlineData(20, 12.21651959, 30.88837790)]
    [InlineData(100, 81.36399125, 121.62679379)]
    [InlineData(1000, 938.97301841, 1063.95213602)]
    public void FR26_TheInterval_EqualsTheExactValues(int count, double low, double high)
    {
        var interval = PoissonInterval.Of(count);

        Assert.Equal(low, interval.Low, 1e-6);
        Assert.Equal(high, interval.High, 1e-6);
    }

    // A database full of breaks must still give finite, ordered ends in a bounded time.
    [Fact]
    public void FR26_TheInterval_OfAVeryLargeCount_IsFiniteAndAroundTheCount()
    {
        const int Count = 1_000_000;

        var (low, high) = PoissonInterval.Of(Count);

        // The normal approximation, 1.96 standard deviations each side, is within 3 of the exact ends at this size.
        Assert.InRange(low, Count - 1963, Count - 1957);
        Assert.InRange(high, Count + 1957, Count + 1965);
    }

    [Fact]
    public void FR26_TheInterval_OfANegativeCount_IsABug_AndThrows() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => PoissonInterval.Of(-1));
}
