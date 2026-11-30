using JSimulator.Core.Models;

namespace JSimulator.Core.Analytical;

/// <summary>
/// Generalized G/G/1 queueing approximation:
/// Lq = ρ²(1 + Cs²)(Ca² + ρ²Cs²) / [2(1 - ρ)(1 + ρ²Cs²)]
/// followed by Wq = Lq/λ, W = Wq + 1/μ, L = λW.
/// </summary>
public static class GG1Calculator
{
    public static QueueMetrics Calculate(QueueInput input)
    {
        var singleInput = MultiServerMath.WithServerCount(input, 1);
        var error = singleInput.Validate();
        if (error != null) throw new InvalidOperationException(error);

        double lambda = singleInput.ArrivalRate;
        double rho = singleInput.Rho;
        double meanService = singleInput.MeanServiceTime;
        double ca2 = singleInput.ArrivalScv;
        double cs2 = singleInput.ServiceScv;

        double rho2 = rho * rho;
        double numerator = rho2 * (1.0 + cs2) * (ca2 + rho2 * cs2);
        double denominator = 2.0 * (1.0 - rho) * (1.0 + rho2 * cs2);
        double lq = numerator / denominator;

        double wq = lq / lambda;
        double w = wq + meanService;
        double l = lambda * w;
        double p0 = 1.0 - rho;

        return new QueueMetrics
        {
            ModelName = "G/G/1",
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
            Ca2 = ca2,
            Cs2 = cs2
        };
    }
}
