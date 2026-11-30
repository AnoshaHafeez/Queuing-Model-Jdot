using JSimulator.Core.Models;

namespace JSimulator.Core.Reporting;

/// <summary>
/// Produces the human-readable formula text and interpretation notes that
/// turn a bare set of numbers into something that reads like an analyst
/// wrote it. Kept separate from <see cref="ReportGenerator"/> so the wording
/// can be tuned/tested independently of PDF layout.
/// </summary>
public static class ReportNarrative
{
    private static string NormalizeModelFamily(string modelName)
    {
        if (modelName.StartsWith("M/M/", StringComparison.OrdinalIgnoreCase) && modelName != "M/M/1") return "M/M/c";
        if (modelName.StartsWith("M/G/", StringComparison.OrdinalIgnoreCase) && modelName != "M/G/1") return "M/G/c";
        if (modelName.StartsWith("G/G/", StringComparison.OrdinalIgnoreCase) && modelName != "G/G/1") return "G/G/c";
        return modelName;
    }

    /// <summary>Short description of the model's assumptions (Kendall notation, arrivals, service).</summary>
    public static string Description(string modelName) => NormalizeModelFamily(modelName) switch
    {
        "M/M/1" => "Poisson arrivals, exponential service time, single server, infinite queue capacity. Exact closed-form solution.",
        "M/G/1" => "Poisson arrivals, general service time distribution with known mean and variance, single server. Exact via the Pollaczek-Khinchine formula.",
        "G/G/1" => "General interarrival and service time distributions, single server. Uses the improved G/G/1 approximation.",
        "M/M/c" => "Poisson arrivals, exponential service times, c identical parallel servers (Erlang-C). Exact closed-form solution.",
        "M/G/c" => "Poisson arrivals, general service time distribution, c identical parallel servers. Scaled from M/M/c via (1 + Cs²)/2.",
        "G/G/c" => "General interarrival and service time distributions, c identical parallel servers. Allen-Cunneen approximation scaled from M/M/c via (Ca² + Cs²)/2.",
        _ => "Queueing model."
    };

    /// <summary>The governing formula(s), written out for the report.</summary>
    public static string Formula(string modelName) => NormalizeModelFamily(modelName) switch
    {
        "M/M/1" =>
            "ρ = λ / μ      Lq = ρ² / (1 - ρ)      P0 = 1 - ρ\n" +
            "Wq = Lq / λ      W = Wq + 1 / μ      L = λ · W",
        "M/G/1" =>
            "Lq = (λ² · σs² + ρ²) / (2 · (1 - ρ))     [Pollaczek-Khinchine]\n" +
            "Wq = Lq / λ      W = Wq + 1 / μ      L = λ · W      P0 = 1 - ρ",
        "G/G/1" =>
            "Lq = ρ²(1 + Cs²)(Ca² + ρ²Cs²) / [2(1 - ρ)(1 + ρ²Cs²)]\n" +
            "Wq = Lq / λ      W = Wq + 1 / μ      L = λ · W      P0 = 1 - ρ",
        "M/M/c" =>
            "a = λ / μ      ρ = λ / (c · μ)      P0 = [Σ(n=0..c-1) aⁿ/n! + (aᶜ/c!) · 1/(1 - ρ)]⁻¹\n" +
            "Lq = P0 · aᶜ · ρ / [c! · (1 - ρ)²]      Wq = Lq / λ      W = Wq + 1 / μ      L = λ · W",
        "M/G/c" =>
            "Wq(M/G/c) = Wq(M/M/c) × (1 + Cs²) / 2      [with Cs² = σs² / (1/μ)²]\n" +
            "Lq = λ · Wq      W = Wq + 1 / μ      L = λ · W",
        "G/G/c" =>
            "Wq(G/G/c) = Wq(M/M/c) × (Ca² + Cs²) / 2    [Allen-Cunneen]\n" +
            "Lq = λ · Wq      W = Wq + 1 / μ      L = λ · W",
        _ => string.Empty
    };

    /// <summary>
    /// Auto-generated plain-English interpretation of a result: utilization
    /// commentary, stability headroom, and model-specific caveats.
    /// </summary>
    public static List<string> Interpretation(QueueInput input, QueueMetrics metrics)
    {
        var notes = new List<string>();
        string family = NormalizeModelFamily(metrics.ModelName);

        string utilizationBand = metrics.Rho switch
        {
            < 0.5 => "lightly loaded — servers spend most of their time idle",
            < 0.75 => "moderately loaded, with a comfortable stability margin",
            < 0.9 => "heavily loaded — queue length grows quickly as ρ approaches 1",
            _ => "close to saturation — small increases in load will cause queue length and wait time to grow sharply"
        };
        notes.Add($"With c = {metrics.ServerCount} server(s) at ρ = {metrics.Rho:P1} (idle fraction = {metrics.IdleProportion:P1}), the system is {utilizationBand}.");

        notes.Add($"On average, an arriving customer waits {metrics.Wq:F4} time units in the queue " +
                   $"and spends {metrics.W:F4} time units in the system overall.");

        notes.Add($"Empty-system probability P0 = {metrics.P0:P2} (zero customers in system).");

        if (family is "G/G/1" or "G/G/c")
        {
            notes.Add($"Variability inputs Ca² = {input.ArrivalScv:F3} and Cs² = {input.ServiceScv:F3} drive the general queueing approximation; cross-check against discrete-event simulation for finite-horizon runs.");
        }
        else if (family is "M/G/1" or "M/G/c")
        {
            notes.Add($"Service time variability (Cs² = {input.ServiceScv:F3}) directly scales queue delay: lower variance reduces Lq and Wq at the same ρ.");
        }

        return notes;
    }

    /// <summary>Interpretation notes comparing a simulation run against its analytical counterpart.</summary>
    public static List<string> SimulationComparison(QueueMetrics analytical, SimulationResult simulation)
    {
        var sim = simulation.Metrics;
        double lqDiffPct = analytical.Lq != 0 ? Math.Abs(sim.Lq - analytical.Lq) / analytical.Lq * 100 : 0;
        double wqDiffPct = analytical.Wq != 0 ? Math.Abs(sim.Wq - analytical.Wq) / analytical.Wq * 100 : 0;

        var notes = new List<string>
        {
            $"The simulation ran {simulation.CustomersSimulated:N0} customers across {sim.ServerCount} server(s)" +
            (simulation.WarmUpCustomersDiscarded > 0
                ? $" ({simulation.WarmUpCustomersDiscarded:N0} discarded as warm-up)."
                : "."),
            $"Simulated Lq ({sim.Lq:F4}) differs from the analytical estimate ({analytical.Lq:F4}) by {lqDiffPct:F1}%; " +
            $"simulated Wq ({sim.Wq:F4}) differs from the analytical estimate ({analytical.Wq:F4}) by {wqDiffPct:F1}%."
        };

        notes.Add(lqDiffPct < 5
            ? "The analytical estimate tracks the simulation closely for this configuration."
            : "The gap between analytical and simulated results reflects finite sample variance, transient startup, or priority discipline differences.");

        return notes;
    }
}
