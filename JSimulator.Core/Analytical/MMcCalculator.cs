using JSimulator.Core.Models;

namespace JSimulator.Core.Analytical;

/// <summary>
/// Exact steady-state Erlang-C formulas for the M/M/c queue
/// (Poisson arrivals, exponential service, c identical parallel servers).
/// </summary>
public static class MMcCalculator
{
    public static QueueMetrics Calculate(QueueInput input)
    {
        var error = input.Validate();
        if (error != null) throw new InvalidOperationException(error);

        int c = input.ServerCount;
        if (c == 1) return MM1Calculator.Calculate(input);

        var mmc = MultiServerMath.ComputeMmcBaseline(input.ArrivalRate, input.ServiceRate, c);

        return new QueueMetrics
        {
            ModelName = $"M/M/{c}",
            ServerCount = c,
            Rho = mmc.Rho,
            OfferedLoad = mmc.OfferedLoad,
            IdleProportion = 1.0 - mmc.Rho,
            L = mmc.L,
            Lq = mmc.Lq,
            W = mmc.W,
            Wq = mmc.Wq,
            AvgResponseTime = mmc.Wq,
            P0 = mmc.P0,
            Ca2 = 1.0,
            Cs2 = 1.0
        };
    }
}
