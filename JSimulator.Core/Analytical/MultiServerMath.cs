using JSimulator.Core.Models;

namespace JSimulator.Core.Analytical;

/// <summary>
/// Shared Erlang-C and multi-server helper math for M/M/c, M/G/c, and G/G/c.
/// </summary>
public static class MultiServerMath
{
    public readonly record struct MmcBaseline(
        double P0,
        double Lq,
        double Wq,
        double W,
        double L,
        double Rho,
        double OfferedLoad);

    /// <summary>
    /// Computes exact Erlang-C baseline metrics for M/M/c without factorial overflow:
    ///   a = λ/μ,  ρ = λ/(c·μ)
    ///   P0 = [ Σ(n=0..c-1) aⁿ/n! + (aᶜ/c!) · 1/(1-ρ) ]⁻¹
    ///   Lq = P0 · aᶜ · ρ / [c! · (1-ρ)²]
    /// </summary>
    public static MmcBaseline ComputeMmcBaseline(double lambda, double mu, int c)
    {
        if (c < 1) throw new ArgumentOutOfRangeException(nameof(c), "Server count must be >= 1.");
        double a = lambda / mu;
        double rho = lambda / (c * mu);

        // Compute a^n / n! iteratively so large c never overflows c!
        double sum = 1.0; // n = 0 term: a^0 / 0! = 1
        double term = 1.0;
        for (int n = 1; n < c; n++)
        {
            term *= a / n;
            sum += term;
        }

        // Now term * (a / c) is a^c / c!
        double acOverCFact = term * (a / c);
        double tail = acOverCFact / (1.0 - rho);
        double p0 = 1.0 / (sum + tail);

        double lq = p0 * acOverCFact * rho / Math.Pow(1.0 - rho, 2);
        double wq = lq / lambda;
        double w = wq + 1.0 / mu;
        double l = lambda * w;

        return new MmcBaseline(p0, lq, wq, w, l, rho, a);
    }

    public static QueueInput WithServerCount(QueueInput source, int serverCount) => new()
    {
        ArrivalRate = source.ArrivalRate,
        ServiceRate = source.ServiceRate,
        ServerCount = serverCount,
        ServiceTimeVariance = source.ServiceTimeVariance,
        ArrivalTimeVariance = source.ArrivalTimeVariance,
        ArrivalDistribution = source.ArrivalDistribution,
        ServiceDistribution = source.ServiceDistribution
    };
}
