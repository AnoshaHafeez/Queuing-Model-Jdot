using JSimulator.Core.Models;

namespace JSimulator.Core.Analytical;

/// <summary>
/// Lee-Longton / Cosmetatos approximation for the M/G/c queue:
///   Wq(M/G/c) ≈ Wq(M/M/c) × (1 + Cs²) / 2
///   Lq = λ · Wq,  W = Wq + 1/μ,  L = λ · W.
/// </summary>
public static class MGcCalculator
{
    public static QueueMetrics Calculate(QueueInput input)
    {
        var error = input.Validate();
        if (error != null) throw new InvalidOperationException(error);

        int c = input.ServerCount;
        if (c == 1) return MG1Calculator.Calculate(input);

        var mmc = MultiServerMath.ComputeMmcBaseline(input.ArrivalRate, input.ServiceRate, c);
        double cs2 = input.ServiceScv;
        double wq = mmc.Wq * ((1.0 + cs2) / 2.0);
        double lq = input.ArrivalRate * wq;
        double w = wq + input.MeanServiceTime;
        double l = input.ArrivalRate * w;

        return new QueueMetrics
        {
            ModelName = $"M/G/{c}",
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
            Ca2 = 1.0,
            Cs2 = cs2
        };
    }
}
