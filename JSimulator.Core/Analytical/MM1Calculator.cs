using JSimulator.Core.Models;

namespace JSimulator.Core.Analytical;

/// <summary>
/// Closed-form steady-state formulas for the M/M/1 queue
/// (Poisson arrivals, exponential service, single server, infinite capacity).
/// </summary>
public static class MM1Calculator
{
    public static QueueMetrics Calculate(QueueInput input)
    {
        var singleInput = MultiServerMath.WithServerCount(input, 1);
        var error = singleInput.Validate();
        if (error != null) throw new InvalidOperationException(error);

        double rho = singleInput.Rho;
        double lambda = singleInput.ArrivalRate;
        double mu = singleInput.ServiceRate;

        // Lq = ρ²/(1-ρ), Wq = Lq/λ, W = Wq + 1/μ, L = λW, P0 = 1-ρ.
        double lq = (rho * rho) / (1.0 - rho);
        double wq = lq / lambda;
        double w = wq + 1.0 / mu;
        double l = lambda * w;
        double p0 = 1.0 - rho;

        return new QueueMetrics
        {
            ModelName = "M/M/1",
            ServerCount = 1,
            Rho = rho,
            OfferedLoad = singleInput.OfferedLoad,
            IdleProportion = 1.0 - rho,
            L = l,
            Lq = lq,
            W = w,
            Wq = wq,
            AvgResponseTime = wq,
            P0 = p0,
            Ca2 = 1.0,
            Cs2 = 1.0
        };
    }

    /// <summary>Probability of exactly n customers in the system, Pn = (1-ρ)ρⁿ.</summary>
    public static double ProbabilityOfN(QueueInput input, int n)
    {
        double rho = input.Rho;
        return (1 - rho) * Math.Pow(rho, n);
    }

    /// <summary>Probability that an arriving customer must wait (system is not empty), = ρ.</summary>
    public static double ProbabilityOfWaiting(QueueInput input) => input.Rho;
}
