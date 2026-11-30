using JSimulator.Core.Models;

namespace JSimulator.Core.Analytical;

/// <summary>
/// Pollaczek-Khinchine formula for the M/G/1 queue
/// (Poisson arrivals, general service time distribution, single server).
/// </summary>
public static class MG1Calculator
{
    public static QueueMetrics Calculate(QueueInput input)
    {
        var singleInput = MultiServerMath.WithServerCount(input, 1);
        var error = singleInput.Validate();
        if (error != null) throw new InvalidOperationException(error);

        double lambda = singleInput.ArrivalRate;
        double rho = singleInput.Rho;
        double meanService = singleInput.MeanServiceTime;
        double varService = singleInput.ServiceTimeVariance;

        // Pollaczek-Khinchine: Lq = (λ² * σs² + ρ²) / (2 * (1 - ρ))
        double lq = (lambda * lambda * varService + rho * rho) / (2.0 * (1.0 - rho));
        double wq = lq / lambda;
        double w = wq + meanService;
        double l = lambda * w;
        double p0 = 1.0 - rho;

        return new QueueMetrics
        {
            ModelName = "M/G/1",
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
            Cs2 = singleInput.ServiceScv
        };
    }
}
