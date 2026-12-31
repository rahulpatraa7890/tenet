namespace Tenet.Profiles.Scorecards;

/// <summary>
/// The exact (Garwood) 95 % Poisson interval on a count (SPEC.md §7.21; DECISIONS W4-f T5.6-3): the means under which a
/// count this high, or this low, still has a probability of 2.5 %. With P the regularised lower gamma function, the
/// probability of at least k events at mean m is P(k, m), so each end is found by bisection on P.
/// </summary>
internal static class PoissonInterval
{
    private const double Tail = 0.025;

    // A term this small against the sum no longer changes a double.
    private const double Negligible = 1e-17;

    /// <summary>The interval on <paramref name="count"/> events; its low end is 0 for no events.</summary>
    public static (double Low, double High) Of(int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        return (count == 0 ? 0 : MeanWhere(count, Tail), MeanWhere(count + 1.0, 1 - Tail));
    }

    // The m with P(shape, m) = probability; P rises with m. The first bound is more than ten standard deviations above
    // the shape, far beyond either end. Bisection stops when no double lies between the bounds.
    private static double MeanWhere(double shape, double probability)
    {
        var logFactorial = LogFactorial(shape);
        var low = 0.0;
        var high = shape + (10 * Math.Sqrt(shape)) + 20;
        while (true)
        {
            var middle = low + ((high - low) / 2);
            if (middle <= low || middle >= high)
            {
                return middle;
            }

            if (RegularisedGamma(shape, middle, logFactorial) < probability)
            {
                low = middle;
            }
            else
            {
                high = middle;
            }
        }
    }

    // P(a, m) = m^a e^-m / a! * (1 + m/(a+1) + m^2/((a+1)(a+2)) + ...). Every term is positive, so nothing cancels, and
    // once the factor is below 1 the terms shrink, so the loop ends.
    private static double RegularisedGamma(double shape, double mean, double logFactorial)
    {
        var term = 1.0;
        var sum = 1.0;
        for (var divisor = shape + 1; term > sum * Negligible; divisor++)
        {
            term *= mean / divisor;
            sum += term;
        }

        return Math.Exp((shape * Math.Log(mean)) - mean - logFactorial + Math.Log(sum));
    }

    private static double LogFactorial(double number)
    {
        var sum = 0.0;
        for (var factor = 2.0; factor <= number; factor++)
        {
            sum += Math.Log(factor);
        }

        return sum;
    }
}
