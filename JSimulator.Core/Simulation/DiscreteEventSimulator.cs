using JSimulator.Core.Analytical;
using JSimulator.Core.Models;

namespace JSimulator.Core.Simulation;

/// <summary>
/// Event-driven Discrete-Event Simulation (DES) engine supporting:
/// - Single and multi-server systems (M/M/c, M/G/c, G/G/c)
/// - FIFO, Non-Preemptive Priority, and Preemptive Priority (lowest priority # = highest priority,
///   FIFO tie-break within same priority, server #1 superiority on ties)
/// - Step-by-step execution as well as full-run mode
/// - Live Waiting Queue inspection plus manual Add/Remove customer actions
/// - Exact time-weighted Lq/L integrals and customer-level Turnaround, Wait, and Response times
/// </summary>
public class DiscreteEventSimulator
{
    private enum EventKind
    {
        Departure = 0, // Processed first at equal timestamps to free completed servers
        Arrival = 1
    }

    private sealed class SimEvent
    {
        public double Time { get; init; }
        public EventKind Kind { get; init; }
        public long Sequence { get; init; }
        public SimCustomerRecord Customer { get; init; } = null!;
        public int ServerId { get; init; }
        public long ExpectedToken { get; init; }
    }

    private sealed class ServerRuntime
    {
        public int ServerId { get; init; }
        public SimCustomerRecord? CurrentCustomer { get; set; }
        public double SegmentStartTime { get; set; }
        public double BusyTime { get; set; }
        public int CustomersServed { get; set; }
        public long ActiveToken { get; set; }
    }

    private SimulationConfig _config = new();
    private RandomVariateGenerator _arrivalGen = null!;
    private RandomVariateGenerator _serviceGen = null!;
    private Random _priorityRand = new();

    private readonly PriorityQueue<SimEvent, (double Time, int Kind, long Seq)> _eventQueue = new();
    private readonly List<SimCustomerRecord> _customers = [];
    private readonly List<SimCustomerRecord> _waitingQueue = [];
    private readonly List<GanttSegment> _completedSegments = [];
    private readonly List<QueueHistoryPoint> _history = [];
    private readonly List<string> _eventLog = [];
    private ServerRuntime[] _servers = [];

    private long _nextSeq;
    private long _nextToken;
    private int _nextCustomerId;
    private int _plannedGeneratedCount;
    private int _plannedCount;
    private double? _clockStopLimit;
    private int _maxQueueLength;
    private double _clock;
    private int _eventsProcessed;
    private double _lastEventClock;
    private double _areaQ;
    private double _areaL;
    private bool _initialized;

    public bool IsInitialized => _initialized;
    public bool IsCompleted => _initialized && _eventQueue.Count == 0 && _servers.All(s => s.CurrentCustomer == null);

    public void Initialize(SimulationConfig config)
    {
        _config = config ?? throw new ArgumentNullException(nameof(config));
        var error = config.Input.Validate(requireStability: false);
        if (error != null) throw new InvalidOperationException(error);

        _eventQueue.Clear();
        _customers.Clear();
        _waitingQueue.Clear();
        _completedSegments.Clear();
        _history.Clear();
        _eventLog.Clear();

        _nextSeq = 0;
        _nextToken = 0;
        _nextCustomerId = 1;
        _plannedGeneratedCount = 0;
        _maxQueueLength = 0;
        _clock = 0.0;
        _eventsProcessed = 0;
        _lastEventClock = 0.0;
        _areaQ = 0.0;
        _areaL = 0.0;

        int c = config.Input.ServerCount;
        _servers = Enumerable.Range(1, c).Select(id => new ServerRuntime { ServerId = id }).ToArray();

        _arrivalGen = CreateGenerator(
            config.Input.ArrivalDistribution,
            config.Input.MeanInterarrivalTime,
            config.Input.ArrivalTimeVariance,
            config.ArrivalMin,
            config.ArrivalMax,
            config.Seed);

        _serviceGen = CreateGenerator(
            config.Input.ServiceDistribution,
            config.Input.MeanServiceTime,
            config.Input.ServiceTimeVariance,
            config.ServiceMin,
            config.ServiceMax,
            config.Seed.HasValue ? config.Seed.Value + 101 : null);

        _priorityRand = config.Seed.HasValue ? new Random(config.Seed.Value + 202) : new Random();

        // Determine stochastic stopping rule:
        // 1) Scripted list -> fixed list length
        // 2) Poisson arrivals -> table length up to CDF = 1.0000
        // 3) Clock StopTime specified -> generate arrivals until ArrivalTime <= StopTime
        // 4) Fallback -> configured CustomerCount
        if (config.ScriptedCustomers != null)
        {
            _clockStopLimit = null;
            _plannedCount = config.ScriptedCustomers.Count;
        }
        else if (config.Input.ArrivalDistribution == DistributionType.Poisson &&
                 config.UsePoissonCdfStop && !config.StopTime.HasValue)
        {
            _clockStopLimit = null;
            _plannedCount = _arrivalGen.PoissonLookupTable.Count;
        }
        else if (config.StopTime.HasValue && config.StopTime.Value > 0)
        {
            _clockStopLimit = config.StopTime.Value;
            _plannedCount = 10_000; // Safety cap for continuous clock mode
        }
        else
        {
            _clockStopLimit = null;
            _plannedCount = Math.Max(0, config.CustomerCount);
        }

        _history.Add(new QueueHistoryPoint(0.0, 0, 0, 0));

        if (_plannedCount > 0)
        {
            var first = CreatePlannedCustomer(_nextCustomerId, 0, 0.0, isFirst: true);
            if (!_clockStopLimit.HasValue || first.ArrivalTime <= _clockStopLimit.Value)
            {
                _nextCustomerId++;
                _plannedGeneratedCount = 1;
                _customers.Add(first);
                EnqueueEvent(first.ArrivalTime, EventKind.Arrival, first, 0, 0);
            }
        }

        _initialized = true;
    }

    public DiscreteSimulationSnapshot RunToCompletion(SimulationConfig config)
    {
        Initialize(config);
        while (StepNextEvent()) { }
        return BuildSnapshot(isStepMode: false);
    }

    /// <summary>Processes a single discrete event (Arrival or Departure). Returns false if no events remain.</summary>
    public bool StepNextEvent()
    {
        if (!_initialized) throw new InvalidOperationException("Call Initialize before stepping.");
        if (_eventQueue.Count == 0) return false;

        var evt = _eventQueue.Dequeue();

        // Skip stale departure events cancelled due to preemption.
        if (evt.Kind == EventKind.Departure)
        {
            var srv = _servers[evt.ServerId - 1];
            if (srv.ActiveToken != evt.ExpectedToken || srv.CurrentCustomer != evt.Customer)
                return _eventQueue.Count > 0;
        }

        AdvanceClockAndAccumulate(evt.Time);
        _eventsProcessed++;

        if (evt.Kind == EventKind.Departure)
            HandleDeparture(evt.Customer, _servers[evt.ServerId - 1]);
        else
            HandleArrival(evt.Customer);

        RecordHistoryPoint();
        return _eventQueue.Count > 0;
    }

    /// <summary>
    /// Injects a live customer at the current simulation clock into the server or waiting queue.
    /// </summary>
    public SimCustomerRecord AddManualCustomer(int priority, double? customServiceTime = null)
    {
        if (!_initialized) throw new InvalidOperationException("Initialize simulation first.");

        VariateTrace serviceTrace = customServiceTime is > 0
            ? new VariateTrace(customServiceTime.Value, null, $"Manual = {customServiceTime.Value:F3}")
            : _serviceGen.NextWithTrace(allowZero: false);

        int clampedPriority = _config.Discipline == QueueDiscipline.Fifo
            ? 1
            : Math.Clamp(priority, 1, Math.Max(1, _config.PriorityClassCount));

        double prevArrival = _customers.Count > 0 ? _customers.Max(c => c.ArrivalTime) : _clock;
        double interarrival = Math.Max(0.0, _clock - prevArrival);

        var manual = new SimCustomerRecord
        {
            Id = _nextCustomerId++,
            InterarrivalTime = interarrival,
            ArrivalTime = _clock,
            ServiceTime = serviceTrace.Value,
            RemainingServiceTime = serviceTrace.Value,
            Priority = clampedPriority,
            Status = CustomerStatus.Generated,
            IsManual = true,
            ArrivalFormula = $"Manual insert at T = {_clock:F3}",
            ServiceRandom = serviceTrace.RandomNumber,
            ServiceFormula = serviceTrace.FormulaTrace
        };

        _customers.Add(manual);
        _eventsProcessed++;
        AssignOrQueueCustomer(manual);
        LogEvent($"t={_clock:F3}: [Manual] {manual.Label} (P{manual.Priority}, S={manual.ServiceTime:F2}) added -> {manual.Status}");
        RecordHistoryPoint();
        return manual;
    }

    /// <summary>
    /// Removes a customer from the waiting queue (renege/cancel). If <paramref name="customerId"/>
    /// is null, removes the last waiting customer (or the only customer in queue).
    /// </summary>
    public SimCustomerRecord? RemoveCustomerFromQueue(int? customerId = null)
    {
        if (!_initialized || _waitingQueue.Count == 0) return null;

        int index = customerId.HasValue
            ? _waitingQueue.FindIndex(c => c.Id == customerId.Value)
            : _waitingQueue.Count - 1;

        if (index < 0) return null;

        var removed = _waitingQueue[index];
        _waitingQueue.RemoveAt(index);
        removed.Status = CustomerStatus.Removed;
        _eventsProcessed++;
        LogEvent($"t={_clock:F3}: [Manual] {removed.Label} removed from waiting queue.");
        RecordHistoryPoint();
        return removed;
    }

    public DiscreteSimulationSnapshot BuildSnapshot(bool isStepMode = true)
    {
        int c = _config.Input.ServerCount;
        bool completed = IsCompleted;
        double observationEnd = Math.Max(_clock, _customers.Where(x => x.DepartureTime.HasValue).Select(x => x.DepartureTime!.Value).DefaultIfEmpty(0.0).Max());
        if (observationEnd <= 0) observationEnd = _clock;

        // Include any active in-progress server time up to _clock when inspecting mid-simulation.
        var serverSummaries = new List<ServerSummary>(c);
        double[] activeExtra = new double[c];
        for (int i = 0; i < c; i++)
        {
            var srv = _servers[i];
            if (srv.CurrentCustomer != null)
                activeExtra[i] = Math.Max(0.0, _clock - srv.SegmentStartTime);
        }

        double totalBusyAll = _servers.Select((s, idx) => s.BusyTime + activeExtra[idx]).Sum();
        double totalServedService = _customers.Where(x => x.Status == CustomerStatus.Served).Sum(x => x.ServiceTime);
        double shareDenominator = totalBusyAll > 0 ? totalBusyAll : Math.Max(1e-9, totalServedService);

        for (int i = 0; i < c; i++)
        {
            var srv = _servers[i];
            double busy = srv.BusyTime + activeExtra[i];
            double idle = Math.Max(0.0, observationEnd - busy);
            double util = observationEnd > 0 ? Math.Clamp(busy / observationEnd, 0.0, 1.0) : 0.0;
            double share = shareDenominator > 0 ? busy / shareDenominator : 0.0;

            serverSummaries.Add(new ServerSummary(
                srv.ServerId,
                $"Server {srv.ServerId}",
                busy,
                idle,
                util,
                share,
                srv.CustomersServed,
                srv.CurrentCustomer?.Label,
                srv.CurrentCustomer?.Priority));
        }

        var warmUp = _config.WarmUpCount > 0 && _config.WarmUpCount < _customers.Count ? _config.WarmUpCount : 0;
        var servedCustomers = _customers
            .Where(x => x.Status == CustomerStatus.Served && x.Id > warmUp)
            .ToList();

        double avgWq = servedCustomers.Count > 0 ? servedCustomers.Average(x => x.WaitTime) : 0.0;
        double avgW = servedCustomers.Count > 0 ? servedCustomers.Average(x => x.TurnaroundTime) : 0.0;
        double avgResp = servedCustomers.Count > 0 ? servedCustomers.Average(x => x.ResponseTime) : 0.0;
        double probWait = servedCustomers.Count > 0
            ? (double)servedCustomers.Count(x => x.WaitTime > 1e-9) / servedCustomers.Count
            : 0.0;

        // Time-weighted queue length and system length from Hand Simulation notes (Area under curve / T_end).
        double timeAvgLq = observationEnd > 0 ? _areaQ / observationEnd : 0.0;
        double timeAvgL = observationEnd > 0 ? _areaL / observationEnd : 0.0;

        double overallUtil = (c > 0 && observationEnd > 0)
            ? Math.Clamp(totalBusyAll / (c * observationEnd), 0.0, 1.0)
            : 0.0;

        double throughput = observationEnd > 0 ? servedCustomers.Count / observationEnd : 0.0;

        // Priority-wise summary table (matching Dr. Shaista Rais's Priority Queue PDF).
        var prioritySummaries = new List<PrioritySummary>();
        if (_config.Discipline != QueueDiscipline.Fifo)
        {
            var grouped = servedCustomers.GroupBy(x => x.Priority).OrderBy(g => g.Key);
            foreach (var g in grouped)
            {
                prioritySummaries.Add(new PrioritySummary(
                    g.Key,
                    $"P{g.Key}",
                    g.Count(),
                    g.Average(x => x.InterarrivalTime),
                    g.Average(x => x.ServiceTime),
                    g.Average(x => x.TurnaroundTime),
                    g.Average(x => x.WaitTime),
                    g.Average(x => x.ResponseTime)));
            }
        }

        // Include active in-progress Gantt segments for live Step Mode rendering.
        var allSegments = new List<GanttSegment>(_completedSegments);
        foreach (var srv in _servers)
        {
            if (srv.CurrentCustomer != null && _clock > srv.SegmentStartTime)
            {
                var cust = srv.CurrentCustomer;
                allSegments.Add(new GanttSegment(
                    cust.Id,
                    cust.Label,
                    srv.ServerId,
                    cust.Priority,
                    srv.SegmentStartTime,
                    _clock,
                    IsPreempted: false,
                    cust.ArrivalTime,
                    cust.WaitTime,
                    cust.ResponseTime,
                    IsActive: true));
            }
        }

        string baseModel = AnalyticalCalculatorFactory.InferModelType(_config.Input);
        string displayModel = baseModel.EndsWith("/c", StringComparison.Ordinal)
            ? baseModel[..^1] + c
            : baseModel;
        string disciplineSuffix = _config.Discipline switch
        {
            QueueDiscipline.PriorityPreemptive => "With Priority (Preemptive)",
            QueueDiscipline.PriorityNonPreemptive => "With Priority (Non-Preemptive)",
            _ => "(FIFO)"
        };

        var metrics = new QueueMetrics
        {
            ModelName = $"{displayModel} Simulation",
            ServerCount = c,
            Rho = overallUtil,
            OfferedLoad = c * overallUtil,
            IdleProportion = Math.Max(0.0, 1.0 - overallUtil),
            L = timeAvgL,
            Lq = timeAvgLq,
            W = avgW,
            Wq = avgWq,
            AvgResponseTime = avgResp,
            P0 = Math.Max(0.0, 1.0 - overallUtil),
            Ca2 = _config.Input.ArrivalScv,
            Cs2 = _config.Input.ServiceScv
        };

        string statusText = completed
            ? "Completed"
            : isStepMode ? "In Progress (Step Mode)" : "Running";

        return new DiscreteSimulationSnapshot
        {
            Clock = _clock,
            EventsProcessed = _eventsProcessed,
            ModelTitle = $"{displayModel} {disciplineSuffix}",
            StatusText = statusText,
            IsCompleted = completed,
            HasPriority = _config.Discipline != QueueDiscipline.Fifo,
            TotalGenerated = _customers.Count,
            TotalServed = _customers.Count(x => x.Status == CustomerStatus.Served),
            TotalRemoved = _customers.Count(x => x.Status == CustomerStatus.Removed),
            MaxQueueLength = _maxQueueLength,
            ProbabilityOfWaiting = probWait,
            Throughput = throughput,
            Metrics = metrics,
            Customers = _customers.Select(x => x.Clone()).ToList(),
            WaitingQueue = _waitingQueue.Select(x => x.Clone()).ToList(),
            ServerSummaries = serverSummaries,
            PrioritySummaries = prioritySummaries,
            GanttSegments = allSegments,
            QueueHistory = _history.ToList(),
            EventLog = _eventLog.TakeLast(100).ToList(),
            PoissonLookupTable = _arrivalGen.PoissonLookupTable,
            ArrivalFormulaSummary = DescribeFormula("Arrival", _config.Input.ArrivalDistribution, _config.Input.ArrivalRate, _config.Input.MeanInterarrivalTime, _config.ArrivalMin, _config.ArrivalMax),
            ServiceFormulaSummary = DescribeFormula("Service", _config.Input.ServiceDistribution, _config.Input.ServiceRate, _config.Input.MeanServiceTime, _config.ServiceMin, _config.ServiceMax)
        };
    }

    private void HandleArrival(SimCustomerRecord customer)
    {
        // Schedule next planned arrival when this customer arrives (stop when Poisson count reached or Clock > StopTime).
        if (!customer.IsManual && _plannedGeneratedCount < _plannedCount)
        {
            int scriptIndex = _plannedGeneratedCount;
            var next = CreatePlannedCustomer(_nextCustomerId, scriptIndex, _clock, isFirst: false);
            if (!_clockStopLimit.HasValue || next.ArrivalTime <= _clockStopLimit.Value)
            {
                _nextCustomerId++;
                _plannedGeneratedCount++;
                _customers.Add(next);
                EnqueueEvent(next.ArrivalTime, EventKind.Arrival, next, 0, 0);
            }
        }

        AssignOrQueueCustomer(customer);
        LogEvent($"t={_clock:F3}: {customer.Label} arrived (P{customer.Priority}, S={customer.ServiceTime:F2}) -> {customer.Status}");
    }

    private void AssignOrQueueCustomer(SimCustomerRecord customer)
    {
        // Rule 1 & 2 from notes: pick lowest-numbered idle server first.
        var idleServer = _servers.FirstOrDefault(s => s.CurrentCustomer == null);
        if (idleServer != null)
        {
            StartService(customer, idleServer);
            return;
        }

        // If Preemptive Priority, check if any server is running a lower-priority (larger number) customer.
        if (_config.Discipline == QueueDiscipline.PriorityPreemptive)
        {
            var victimServer = _servers
                .Where(s => s.CurrentCustomer != null && s.CurrentCustomer.Priority > customer.Priority)
                .OrderByDescending(s => s.CurrentCustomer!.Priority) // lowest priority (highest number)
                .ThenBy(s => s.ServerId)                             // server #1 superiority on ties
                .FirstOrDefault();

            if (victimServer != null)
            {
                PreemptServer(victimServer, customer);
                return;
            }
        }

        customer.Status = CustomerStatus.InQueue;
        InsertIntoWaitingQueue(customer);
    }

    private void PreemptServer(ServerRuntime server, SimCustomerRecord incoming)
    {
        var victim = server.CurrentCustomer!;
        double worked = Math.Max(0.0, _clock - server.SegmentStartTime);
        server.BusyTime += worked;
        victim.RemainingServiceTime = Math.Max(0.0, victim.RemainingServiceTime - worked);
        victim.Status = CustomerStatus.Preempted;
        victim.PreemptionCount++;

        if (worked > 1e-9)
        {
            _completedSegments.Add(new GanttSegment(
                victim.Id,
                victim.Label,
                server.ServerId,
                victim.Priority,
                server.SegmentStartTime,
                _clock,
                IsPreempted: true,
                victim.ArrivalTime,
                victim.WaitTime,
                victim.ResponseTime));
        }

        // Invalidate victim's old departure event by advancing token when incoming starts.
        InsertIntoWaitingQueue(victim);
        LogEvent($"t={_clock:F3}: {incoming.Label} (P{incoming.Priority}) preempted {victim.Label} (P{victim.Priority}) on S{server.ServerId}");
        StartService(incoming, server);
    }

    private void HandleDeparture(SimCustomerRecord customer, ServerRuntime server)
    {
        double worked = Math.Max(0.0, _clock - server.SegmentStartTime);
        server.BusyTime += worked;
        server.CustomersServed++;

        customer.RemainingServiceTime = 0.0;
        customer.DepartureTime = _clock;
        customer.Status = CustomerStatus.Served;

        _completedSegments.Add(new GanttSegment(
            customer.Id,
            customer.Label,
            server.ServerId,
            customer.Priority,
            server.SegmentStartTime,
            _clock,
            IsPreempted: false,
            customer.ArrivalTime,
            customer.WaitTime,
            customer.ResponseTime));

        server.CurrentCustomer = null;
        server.ActiveToken = ++_nextToken;

        LogEvent($"t={_clock:F3}: {customer.Label} departed S{server.ServerId} (TAT={customer.TurnaroundTime:F2}, Wait={customer.WaitTime:F2})");

        if (_waitingQueue.Count > 0)
        {
            var next = _waitingQueue[0];
            _waitingQueue.RemoveAt(0);
            StartService(next, server);
        }
    }

    private void StartService(SimCustomerRecord customer, ServerRuntime server)
    {
        customer.ServiceStartTime ??= _clock;
        customer.AssignedServer = server.ServerId;
        customer.Status = CustomerStatus.InService;

        server.CurrentCustomer = customer;
        server.SegmentStartTime = _clock;
        long token = ++_nextToken;
        server.ActiveToken = token;

        double depTime = _clock + Math.Max(1e-6, customer.RemainingServiceTime);
        EnqueueEvent(depTime, EventKind.Departure, customer, server.ServerId, token);
    }

    private void InsertIntoWaitingQueue(SimCustomerRecord customer)
    {
        if (_config.Discipline == QueueDiscipline.Fifo)
        {
            // Keep arrival order even if a manual item arrives.
            int idx = _waitingQueue.FindIndex(c => c.ArrivalTime > customer.ArrivalTime);
            if (idx < 0) _waitingQueue.Add(customer);
            else _waitingQueue.Insert(idx, customer);
        }
        else
        {
            // Rule 1 & 2: smallest priority number first, FIFO (arrival time, then Id) within same priority.
            int idx = _waitingQueue.FindIndex(c =>
                c.Priority > customer.Priority ||
                (c.Priority == customer.Priority && (c.ArrivalTime > customer.ArrivalTime ||
                    (Math.Abs(c.ArrivalTime - customer.ArrivalTime) < 1e-12 && c.Id > customer.Id))));

            if (idx < 0) _waitingQueue.Add(customer);
            else _waitingQueue.Insert(idx, customer);
        }

        if (_waitingQueue.Count > _maxQueueLength)
            _maxQueueLength = _waitingQueue.Count;
    }

    private void AdvanceClockAndAccumulate(double newTime)
    {
        double dt = Math.Max(0.0, newTime - _lastEventClock);
        if (dt > 0)
        {
            int qCount = _waitingQueue.Count;
            int busyCount = _servers.Count(s => s.CurrentCustomer != null);
            _areaQ += qCount * dt;
            _areaL += (qCount + busyCount) * dt;
        }
        _clock = newTime;
        _lastEventClock = newTime;
    }

    private void RecordHistoryPoint()
    {
        // Cap recorded points on ultra-large runs so charts remain responsive while preserving small/medium steps.
        if (_history.Count < 4000 || _eventsProcessed % 10 == 0 || IsCompleted)
        {
            int q = _waitingQueue.Count;
            int busy = _servers.Count(s => s.CurrentCustomer != null);
            _history.Add(new QueueHistoryPoint(_clock, q, q + busy, busy));
        }
    }

    private void LogEvent(string message)
    {
        if (_eventLog.Count >= 500) _eventLog.RemoveAt(0);
        _eventLog.Add(message);
    }

    private void EnqueueEvent(double time, EventKind kind, SimCustomerRecord customer, int serverId, long token)
    {
        long seq = ++_nextSeq;
        _eventQueue.Enqueue(new SimEvent
        {
            Time = time,
            Kind = kind,
            Sequence = seq,
            Customer = customer,
            ServerId = serverId,
            ExpectedToken = token
        }, (time, (int)kind, seq));
    }

    private SimCustomerRecord CreatePlannedCustomer(int id, int scriptIndex, double currentClock, bool isFirst)
    {
        if (_config.ScriptedCustomers != null && scriptIndex < _config.ScriptedCustomers.Count)
        {
            var scripted = _config.ScriptedCustomers[scriptIndex];
            double inter = scripted.InterarrivalTime;
            double arr = isFirst && _config.FirstArrivalAtZero ? 0.0 : currentClock + inter;
            return new SimCustomerRecord
            {
                Id = id,
                InterarrivalTime = isFirst && _config.FirstArrivalAtZero ? 0.0 : inter,
                ArrivalTime = arr,
                ServiceTime = scripted.ServiceTime,
                RemainingServiceTime = scripted.ServiceTime,
                Priority = scripted.Priority,
                Status = CustomerStatus.Generated,
                ArrivalFormula = "Scripted",
                ServiceFormula = "Scripted"
            };
        }

        bool firstAtZero = isFirst && _config.FirstArrivalAtZero;
        VariateTrace arrTrace = firstAtZero
            ? new VariateTrace(0.0, null, "First customer arrives at T = 0")
            : _arrivalGen.NextWithTrace(allowZero: true);

        double arrivalTime = firstAtZero ? 0.0 : currentClock + arrTrace.Value;
        VariateTrace svcTrace = _serviceGen.NextWithTrace(allowZero: false);
        int priority = _config.Discipline == QueueDiscipline.Fifo ? 1 : GeneratePriority();

        return new SimCustomerRecord
        {
            Id = id,
            InterarrivalTime = arrTrace.Value,
            ArrivalTime = arrivalTime,
            ServiceTime = svcTrace.Value,
            RemainingServiceTime = svcTrace.Value,
            Priority = priority,
            Status = CustomerStatus.Generated,
            ArrivalRandom = arrTrace.RandomNumber,
            ArrivalFormula = arrTrace.FormulaTrace,
            ServiceRandom = svcTrace.RandomNumber,
            ServiceFormula = svcTrace.FormulaTrace
        };
    }

    private static string DescribeFormula(
        string kind,
        DistributionType dist,
        double rate,
        double mean,
        double? min,
        double? max) => dist switch
    {
        DistributionType.Poisson =>
            $"{kind} (Poisson Lookup): P(x) = e^(-{mean:F2})·{mean:F2}^x / x!, stop when CDF = 1.0000; match R ∈ [Cum Prob Lookup, Cum Prob]",
        DistributionType.Exponential =>
            $"{kind} (Exponential): X = -ln(R) / {rate:F4} = -{mean:F2} · ln(R)",
        DistributionType.Uniform when min.HasValue && max.HasValue =>
            $"{kind} (Uniform [{min:F2}, {max:F2}]): X = {min:F2} + ({max:F2} - {min:F2}) · R",
        DistributionType.Uniform =>
            $"{kind} (Uniform): X = a + (b - a) · R (mean = {mean:F2})",
        DistributionType.Normal =>
            $"{kind} (Normal): X = {mean:F2} + Z · σ",
        DistributionType.Gamma =>
            $"{kind} (Gamma): X = scale · Gamma(shape) (mean = {mean:F2})",
        _ => $"{kind} (Deterministic): X = {mean:F2}"
    };

    // Weighted priority sampling: when custom weights are not provided, uses increasing
    // default weights [1, 2, ..., K] so P1 (highest priority) is rarest and PK is most common.
    private int GeneratePriority()
    {
        int k = Math.Max(1, _config.PriorityClassCount);
        if (k == 1) return 1;

        var weights = _config.PriorityWeights;
        if (weights == null || weights.Length != k || weights.Where(w => w > 0).Sum() <= 0)
            weights = Enumerable.Range(1, k).Select(i => (double)i).ToArray();

        double total = weights.Where(w => w > 0).Sum();
        double r = _priorityRand.NextDouble() * total;
        double acc = 0.0;
        for (int i = 0; i < k; i++)
        {
            acc += Math.Max(0.0, weights[i]);
            if (r <= acc) return i + 1;
        }
        return k;
    }

    private static RandomVariateGenerator CreateGenerator(
        DistributionType dist,
        double mean,
        double variance,
        double? min,
        double? max,
        int? seed)
    {
        if (dist == DistributionType.Uniform && min.HasValue && max.HasValue)
            return RandomVariateGenerator.CreateUniform(min.Value, max.Value, seed);

        return new RandomVariateGenerator(dist, mean, variance, seed);
    }
}
