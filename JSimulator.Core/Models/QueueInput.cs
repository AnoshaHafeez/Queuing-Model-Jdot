namespace JSimulator.Core.Models;

/// <summary>
/// Parameters describing a single- or multi-server queueing system.
/// Not every field is used by every model: M/M/1 and M/M/c only need
/// <see cref="ArrivalRate"/>, <see cref="ServiceRate"/>, and <see cref="ServerCount"/>;
/// M/G/1 and M/G/c additionally need <see cref="ServiceTimeVariance"/>;
/// G/G/1 and G/G/c additionally need <see cref="ArrivalTimeVariance"/>.
/// </summary>
public class QueueInput
{
    /// <summary>Mean arrival rate, λ (customers per unit time).</summary>
    public double ArrivalRate { get; set; }

    /// <summary>Mean service rate per server, μ (customers per unit time).</summary>
    public double ServiceRate { get; set; }

    /// <summary>Number of identical parallel servers, c (must be >= 1).</summary>
    public int ServerCount { get; set; } = 1;

    /// <summary>Variance of the service time distribution (σs²). Required for M/G/* and G/G/*.</summary>
    public double ServiceTimeVariance { get; set; }

    /// <summary>Variance of the interarrival time distribution (σa²). Required for G/G/*.</summary>
    public double ArrivalTimeVariance { get; set; }

    /// <summary>Distribution family used to generate interarrival times in the simulation.</summary>
    public DistributionType ArrivalDistribution { get; set; } = DistributionType.Exponential;

    /// <summary>Distribution family used to generate service times in the simulation.</summary>
    public DistributionType ServiceDistribution { get; set; } = DistributionType.Exponential;

    /// <summary>Mean service time, E[S] = 1/μ.</summary>
    public double MeanServiceTime => ServiceRate > 0 ? 1.0 / ServiceRate : 0.0;

    /// <summary>Mean interarrival time, E[A] = 1/λ.</summary>
    public double MeanInterarrivalTime => ArrivalRate > 0 ? 1.0 / ArrivalRate : 0.0;

    /// <summary>Offered load (traffic intensity in Erlangs), a = λ/μ.</summary>
    public double OfferedLoad => ServiceRate > 0 ? ArrivalRate / ServiceRate : double.PositiveInfinity;

    /// <summary>Server utilization factor, ρ = λ/(c·μ). Must be less than 1 for stability.</summary>
    public double Rho => (ServiceRate > 0 && ServerCount > 0)
        ? ArrivalRate / (ServerCount * ServiceRate)
        : double.PositiveInfinity;

    /// <summary>Proportion of time each server is idle on average, 1 - ρ.</summary>
    public double IdleProportion => Math.Max(0.0, 1.0 - Rho);

    /// <summary>Squared coefficient of variation of service time, Cs² = σs² / E[S]².</summary>
    public double ServiceScv => MeanServiceTime > 0 ? ServiceTimeVariance / (MeanServiceTime * MeanServiceTime) : 0.0;

    /// <summary>Squared coefficient of variation of interarrival time, Ca² = σa² / E[A]².</summary>
    public double ArrivalScv => MeanInterarrivalTime > 0 ? ArrivalTimeVariance / (MeanInterarrivalTime * MeanInterarrivalTime) : 0.0;

    /// <summary>Basic validation shared by all analytical calculators. Returns null if valid, otherwise an error message.</summary>
    public string? Validate() => Validate(requireStability: true);

    /// <summary>Validates inputs; simulation runs may allow ρ >= 1 for transient/finite-horizon inspection.</summary>
    public string? Validate(bool requireStability)
    {
        if (ServerCount < 1) return "Number of servers (c) must be at least 1.";
        if (ArrivalRate <= 0) return "Arrival rate (λ) must be greater than 0.";
        if (ServiceRate <= 0) return "Service rate (μ) must be greater than 0.";
        if (requireStability && Rho >= 1.0)
        {
            string denom = ServerCount == 1 ? "μ" : $"c·μ ({ServerCount}×{ServiceRate:F4})";
            return $"System is unstable: ρ = λ/({denom}) = {Rho:F4} ≥ 1. Queue will grow without bound — stop here per stability check.";
        }
        if (ServiceTimeVariance < 0) return "Service time variance cannot be negative.";
        if (ArrivalTimeVariance < 0) return "Arrival time variance cannot be negative.";
        return null;
    }
}
