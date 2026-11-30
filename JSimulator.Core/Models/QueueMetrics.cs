namespace JSimulator.Core.Models;

/// <summary>
/// Standard steady-state performance metrics for a single- or multi-server queueing system.
/// </summary>
public class QueueMetrics
{
    /// <summary>Name of the model that produced these metrics (e.g. "M/M/1", "M/M/3").</summary>
    public string ModelName { get; set; } = string.Empty;

    /// <summary>Number of servers, c.</summary>
    public int ServerCount { get; set; } = 1;

    /// <summary>Traffic intensity / server utilization, ρ = λ/(c·μ).</summary>
    public double Rho { get; set; }

    /// <summary>Offered load, a = λ/μ.</summary>
    public double OfferedLoad { get; set; }

    /// <summary>Proportion of time servers are idle, 1 - ρ.</summary>
    public double IdleProportion { get; set; }

    /// <summary>Expected number of customers in the system, L.</summary>
    public double L { get; set; }

    /// <summary>Expected number of customers in the queue (not being served), Lq.</summary>
    public double Lq { get; set; }

    /// <summary>Expected time a customer spends in the system (turnaround time), W.</summary>
    public double W { get; set; }

    /// <summary>Expected time a customer spends waiting in the queue, Wq.</summary>
    public double Wq { get; set; }

    /// <summary>Average response time (first service start minus arrival). Equals Wq for non-preemptive/FIFO.</summary>
    public double AvgResponseTime { get; set; }

    /// <summary>Probability the system is completely empty (0 customers), P0.</summary>
    public double P0 { get; set; }

    /// <summary>Squared coefficient of variation of interarrival times, Ca².</summary>
    public double Ca2 { get; set; }

    /// <summary>Squared coefficient of variation of service times, Cs².</summary>
    public double Cs2 { get; set; }

    public override string ToString() =>
        $"{ModelName}: c={ServerCount} ρ={Rho:F4} L={L:F4} Lq={Lq:F4} W={W:F4} Wq={Wq:F4} P0={P0:F4}";
}
