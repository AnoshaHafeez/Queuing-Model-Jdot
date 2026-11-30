using JSimulator.Core.Models;

namespace JSimulator.Core.Analytical;

/// <summary>
/// Allen-Cunneen approximation for the G/G/c queue:
///   Wq(G/G/c) ≈ Wq(M/M/c) × (Ca² + Cs²) / 2
///   Lq = λ · Wq,  W = Wq + 1/μ,  L = λ · W.
/// </summary>
public static class GGcCalculator
{
    public static QueueMetrics Calculate(QueueInput input)
    {
        var error = input.Validate();
        if (error != null) throw new InvalidOperationException(error);

        int c = input.ServerCount;
        if (c == 1) return GG1Calculator.Calculate(input);

        var mmc = MultiServerMath.ComputeMmcBaseline(input.ArrivalRate, input.ServiceRate, c);
        double ca2 = input.ArrivalScv;
        double cs2 = input.ServiceScv;
        double wq = mmc.Wq * ((ca2 + cs2) / 2.0);
        double lq = input.ArrivalRate * wq;
        double w = wq + input.MeanServiceTime;
        double l = input.ArrivalRate * w;

        return new QueueMetrics
        {
            ModelName = $"G/G/{c}",
            ServerCount = c,
            Rho = mmc.Rho,
            OfferedLoad = mmc.OfferedLoad,
            IdleProportion = 1.0 - mmc.Rho,
            L = l,
            Lq = lq,
            W = w,
            Wq = wq,
            AvgResponseTime = wq,
            P0 = mmc.P0,
            Ca2 = ca2,
            Cs2 = cs2
        };
    }
}
