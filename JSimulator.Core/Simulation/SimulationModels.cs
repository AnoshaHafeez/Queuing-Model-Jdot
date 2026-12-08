using JSimulator.Core.Models;

namespace JSimulator.Core.Simulation;

public enum QueueDiscipline
{
    Fifo,
    PriorityNonPreemptive,
    PriorityPreemptive
}

public enum CustomerStatus
{
    Generated,
    InQueue,
    InService,
    Preempted,
    Served,
    Removed
}

public sealed record ScriptedCustomerInput(double InterarrivalTime, double ServiceTime, int Priority = 1);

/// <summary>
/// One row of the discrete Poisson CDF lookup table:
/// P(X = x) = e^(-λ)·λ^x / x!, CDF(x) = Σ P(i), CumProbLookup = prev CDF + 0.0001.
/// </summary>
public sealed record PoissonLookupRow(
    int Value,
    double Pmf,
    double CumulativeProb,
    double CumProbLookup);

public class SimulationConfig
{
    public QueueInput Input { get; set; } = new();
    public int CustomerCount { get; set; } = 30;
    /// <summary>When set for non-Poisson arrivals, arrivals stop once clock exceeds StopTime.</summary>
    public double? StopTime { get; set; }
    /// <summary>When true for Poisson arrivals, simulation size follows the CDF=1.0000 lookup table.</summary>
    public bool UsePoissonCdfStop { get; set; } = true;
    public int WarmUpCount { get; set; } = 0;
    public QueueDiscipline Discipline { get; set; } = QueueDiscipline.Fifo;
    public int PriorityClassCount { get; set; } = 3;
    public double[]? PriorityWeights { get; set; }
    public bool FirstArrivalAtZero { get; set; } = true;
    public double? ArrivalMin { get; set; }
    public double? ArrivalMax { get; set; }
    public double? ServiceMin { get; set; }
    public double? ServiceMax { get; set; }
    public int? Seed { get; set; }
    public IReadOnlyList<ScriptedCustomerInput>? ScriptedCustomers { get; set; }
}

public class SimCustomerRecord
{
    public int Id { get; init; }
    public string Label => $"C{Id}";
    public double InterarrivalTime { get; init; }
    public double ArrivalTime { get; init; }
    public double ServiceTime { get; init; }
    public double RemainingServiceTime { get; set; }
    public int Priority { get; init; } = 1;
    public string PriorityLabel => $"P{Priority}";
    public int? AssignedServer { get; set; }
    public string ServerLabel => AssignedServer.HasValue ? $"S{AssignedServer.Value}" : "-";
    public double? ServiceStartTime { get; set; }
    public double? DepartureTime { get; set; }
    public CustomerStatus Status { get; set; } = CustomerStatus.Generated;
    public int PreemptionCount { get; set; }
    public bool IsManual { get; init; }
    public double? ArrivalRandom { get; init; }
    public string ArrivalFormula { get; init; } = string.Empty;
    public double? ServiceRandom { get; init; }
    public string ServiceFormula { get; init; } = string.Empty;

    /// <summary>Response time = First Service Start Time - Arrival Time.</summary>
    public double ResponseTime => ServiceStartTime.HasValue
        ? Math.Max(0.0, ServiceStartTime.Value - ArrivalTime)
        : 0.0;

    /// <summary>Turnaround time = Service End Time - Arrival Time.</summary>
    public double TurnaroundTime => DepartureTime.HasValue
        ? Math.Max(0.0, DepartureTime.Value - ArrivalTime)
        : 0.0;

    /// <summary>Wait time = Turnaround Time - Service Time (includes preempted waiting).</summary>
    public double WaitTime => DepartureTime.HasValue
        ? Math.Max(0.0, TurnaroundTime - ServiceTime)
        : ResponseTime;

    public SimCustomerRecord Clone() => new()
    {
        Id = Id,
        InterarrivalTime = InterarrivalTime,
        ArrivalTime = ArrivalTime,
        ServiceTime = ServiceTime,
        RemainingServiceTime = RemainingServiceTime,
        Priority = Priority,
        AssignedServer = AssignedServer,
        ServiceStartTime = ServiceStartTime,
        DepartureTime = DepartureTime,
        Status = Status,
        PreemptionCount = PreemptionCount,
        IsManual = IsManual,
        ArrivalRandom = ArrivalRandom,
        ArrivalFormula = ArrivalFormula,
        ServiceRandom = ServiceRandom,
        ServiceFormula = ServiceFormula
    };
}

public sealed record GanttSegment(
    int CustomerId,
    string CustomerLabel,
    int ServerId,
    int Priority,
    double StartTime,
    double EndTime,
    bool IsPreempted,
    double CustomerArrivalTime,
    double CustomerTotalWait,
    double CustomerResponseTime,
    bool IsActive = false)
{
    public double Duration => Math.Max(0.0, EndTime - StartTime);
}

public sealed record ServerSummary(
    int ServerId,
    string ServerName,
    double BusyTime,
    double IdleTime,
    double Utilization,
    double ServiceShare,
    int CustomersServed,
    string? CurrentCustomerLabel,
    int? CurrentPriority);

public sealed record PrioritySummary(
    int PriorityClass,
    string PriorityLabel,
    int Count,
    double AvgInterarrival,
    double AvgService,
    double AvgTurnaround,
    double AvgWait,
    double AvgResponse);

public sealed record QueueHistoryPoint(double Time, int QueueLength, int InSystemLength, int BusyServers);

public class DiscreteSimulationSnapshot
{
    public double Clock { get; init; }
    public int EventsProcessed { get; init; }
    public string ModelTitle { get; init; } = string.Empty;
    public string StatusText { get; init; } = string.Empty;
    public bool IsCompleted { get; init; }
    public bool HasPriority { get; init; }
    public int TotalGenerated { get; init; }
    public int TotalServed { get; init; }
    public int TotalRemoved { get; init; }
    public int MaxQueueLength { get; init; }
    public double ProbabilityOfWaiting { get; init; }
    public double Throughput { get; init; }

    public QueueMetrics Metrics { get; init; } = new();
    public IReadOnlyList<SimCustomerRecord> Customers { get; init; } = [];
    public IReadOnlyList<SimCustomerRecord> WaitingQueue { get; init; } = [];
    public IReadOnlyList<ServerSummary> ServerSummaries { get; init; } = [];
    public IReadOnlyList<PrioritySummary> PrioritySummaries { get; init; } = [];
    public IReadOnlyList<GanttSegment> GanttSegments { get; init; } = [];
    public IReadOnlyList<QueueHistoryPoint> QueueHistory { get; init; } = [];
    public IReadOnlyList<string> EventLog { get; init; } = [];
    public IReadOnlyList<PoissonLookupRow> PoissonLookupTable { get; init; } = [];
    public bool HasPoissonLookupTable => PoissonLookupTable.Count > 0;
    public string ArrivalFormulaSummary { get; init; } = string.Empty;
    public string ServiceFormulaSummary { get; init; } = string.Empty;
}
