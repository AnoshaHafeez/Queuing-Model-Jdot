using JSimulator.Core.Analytical;
using JSimulator.Core.Models;
using JSimulator.Core.Simulation;

namespace JSimulator.Tests;

internal static class Program
{
    private static int _passed;
    private static int _failed;

    public static int Main()
    {
        Run("Analytical M/M/1 (Notes p.19-20)", TestMM1);
        Run("Analytical M/G/1 Uniform (Notes p.21-22)", TestMG1);
        Run("Analytical G/G/1 Formula Reduction & General", TestGG1);
        Run("Analytical M/M/3 Emergency Room (Notes p.27-28)", TestMMc);
        Run("Analytical M/G/c and G/G/c", TestMGcAndGGc);
        Run("Stability Check (rho >= 1 throws)", TestStabilityValidation);
        Run("DES M/M/1 Preemptive Priority (Notes PDF p.1)", TestDesMm1Priority);
        Run("DES M/M/2 Preemptive Priority + Gantt (Notes PDF p.2-3)", TestDesMm2Priority);
        Run("DES Step Mode + Manual Add/Remove Queue", TestStepModeAndManualQueue);
        Run("RandomVariateGenerator Poisson & Uniform [a,b]", TestDistributions);
        Run("Poisson CDF=1 Lookup Table & Trace Formulas", TestPoissonCdfStopAndFormulas);
        Run("Clock-Based StopTime for General Arrivals", TestClockStopTime);
        Run("Default Weighted Priority Sampling", TestDefaultWeightedPriority);
        Run("Monte Carlo M/M/2 & M/G/2 Convergence", TestMonteCarloConvergence);

        Console.WriteLine($"\nSummary: {_passed} passed, {_failed} failed.");
        return _failed == 0 ? 0 : 1;
    }

    private static void Run(string name, Action test)
    {
        try
        {
            test();
            _passed++;
            Console.WriteLine($"[PASS] {name}");
        }
        catch (Exception ex)
        {
            _failed++;
            Console.WriteLine($"[FAIL] {name}: {ex.Message}");
        }
    }

    private static void AssertClose(double actual, double expected, double tol, string label)
    {
        if (Math.Abs(actual - expected) > tol || double.IsNaN(actual))
            throw new Exception($"{label}: expected {expected:F6}, got {actual:F6} (tol {tol})");
    }

    private static void AssertTrue(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    private static void TestMM1()
    {
        var input = new QueueInput { ArrivalRate = 1.0 / 10.0, ServiceRate = 1.0 / 8.0, ServerCount = 1 };
        var m = MM1Calculator.Calculate(input);
        AssertClose(m.Rho, 0.8, 1e-6, "Rho");
        AssertClose(m.IdleProportion, 0.2, 1e-6, "Idle");
        AssertClose(m.Lq, 3.2, 1e-6, "Lq");
        AssertClose(m.Wq, 32.0, 1e-6, "Wq");
        AssertClose(m.W, 40.0, 1e-6, "W");
        AssertClose(m.L, 4.0, 1e-6, "L");
    }

    private static void TestMG1()
    {
        double varS = Math.Pow(9.0 - 7.0, 2) / 12.0; // 1/3
        var input = new QueueInput
        {
            ArrivalRate = 1.0 / 10.0,
            ServiceRate = 1.0 / 8.0,
            ServerCount = 1,
            ServiceTimeVariance = varS
        };
        var m = MG1Calculator.Calculate(input);
        AssertClose(m.Rho, 0.8, 1e-6, "Rho");
        AssertClose(m.Lq, 1.6083333, 1e-5, "Lq");
        AssertClose(m.Wq, 16.0833333, 1e-4, "Wq");
        AssertClose(m.W, 24.0833333, 1e-4, "W");
        AssertClose(m.L, 2.4083333, 1e-5, "L");
    }

    private static void TestGG1()
    {
        // When Ca^2 = 1 and Cs^2 = 1, formula reduces to exact M/M/1: Lq = rho^2/(1-rho)
        var mmInput = new QueueInput
        {
            ArrivalRate = 0.1,
            ServiceRate = 0.125,
            ServerCount = 1,
            ArrivalTimeVariance = 100.0, // Ca^2 = 100 / 10^2 = 1
            ServiceTimeVariance = 64.0   // Cs^2 = 64 / 8^2 = 1
        };
        var gg = GG1Calculator.Calculate(mmInput);
        AssertClose(gg.Lq, 3.2, 1e-6, "G/G/1->M/M/1 Lq");

        // When Ca^2 = 1 and Cs^2 != 1, formula reduces to exact Pollaczek-Khinchine M/G/1
        var mgInput = new QueueInput
        {
            ArrivalRate = 0.1,
            ServiceRate = 0.125,
            ServerCount = 1,
            ArrivalTimeVariance = 100.0,
            ServiceTimeVariance = 1.0 / 3.0
        };
        var ggMg = GG1Calculator.Calculate(mgInput);
        var mg = MG1Calculator.Calculate(mgInput);
        AssertClose(ggMg.Lq, mg.Lq, 1e-6, "G/G/1->M/G/1 Lq");
    }

    private static void TestMMc()
    {
        // Emergency room: c=3, lambda=12/hr, mean service = 10 min = 1/6 hr => mu = 6/hr
        var input = new QueueInput { ArrivalRate = 12.0, ServiceRate = 6.0, ServerCount = 3 };
        var m = MMcCalculator.Calculate(input);
        AssertClose(m.Rho, 2.0 / 3.0, 1e-6, "Rho");
        AssertClose(m.OfferedLoad, 2.0, 1e-6, "OfferedLoad");
        AssertClose(m.P0, 1.0 / 9.0, 1e-6, "P0");
        AssertClose(m.Lq, 8.0 / 9.0, 1e-6, "Lq");
        AssertClose(m.Wq * 60.0, 4.444444, 1e-4, "Wq (min)");
        AssertClose(m.L, 2.888889, 1e-5, "L");
        AssertClose(m.W * 60.0, 14.444444, 1e-4, "W (min)");
    }

    private static void TestMGcAndGGc()
    {
        var input = new QueueInput
        {
            ArrivalRate = 12.0,
            ServiceRate = 6.0,
            ServerCount = 3,
            ServiceTimeVariance = Math.Pow(1.0 / 6.0, 2) * 0.25, // Cs^2 = 0.25
            ArrivalTimeVariance = Math.Pow(1.0 / 12.0, 2) * 0.5   // Ca^2 = 0.5
        };
        var mmc = MMcCalculator.Calculate(input);
        var mgc = MGcCalculator.Calculate(input);
        var ggc = GGcCalculator.Calculate(input);

        AssertClose(mgc.Wq, mmc.Wq * (1.0 + 0.25) / 2.0, 1e-6, "M/G/c Wq");
        AssertClose(mgc.Lq, input.ArrivalRate * mgc.Wq, 1e-6, "M/G/c Lq");
        AssertClose(ggc.Wq, mmc.Wq * (0.5 + 0.25) / 2.0, 1e-6, "G/G/c Wq");
        AssertClose(ggc.L, input.ArrivalRate * ggc.W, 1e-6, "G/G/c L");
    }

    private static void TestStabilityValidation()
    {
        var unstable = new QueueInput { ArrivalRate = 10, ServiceRate = 5, ServerCount = 2 }; // rho = 1.0
        bool threw = false;
        try { MMcCalculator.Calculate(unstable); }
        catch (InvalidOperationException) { threw = true; }
        AssertTrue(threw, "Expected InvalidOperationException for rho >= 1");
    }

    private static IReadOnlyList<ScriptedCustomerInput> GetNotesCustomers() => new List<ScriptedCustomerInput>
    {
        new(0, 11, 2),
        new(5, 12, 2),
        new(2, 9, 1),
        new(1, 14, 2),
        new(1, 20, 3),
        new(7, 12, 2),
        new(4, 20, 3)
    };

    private static void TestDesMm1Priority()
    {
        var config = new SimulationConfig
        {
            Input = new QueueInput { ArrivalRate = 0.35, ServiceRate = 1.0 / 14.0, ServerCount = 1 },
            CustomerCount = 7,
            Discipline = QueueDiscipline.PriorityPreemptive,
            PriorityClassCount = 3,
            FirstArrivalAtZero = true,
            ScriptedCustomers = GetNotesCustomers()
        };

        var snap = new DiscreteEventSimulator().RunToCompletion(config);
        AssertClose(snap.Metrics.W, 40.428571, 1e-4, "M/M/1 Priority Avg TAT");
        AssertClose(snap.Metrics.Wq, 26.428571, 1e-4, "M/M/1 Priority Avg WT");
        AssertClose(snap.Metrics.AvgResponseTime, 25.142857, 1e-4, "M/M/1 Priority Avg Resp");

        var c1 = snap.Customers[0];
        AssertClose(c1.ServiceStartTime!.Value, 0.0, 1e-6, "C1 ST");
        AssertClose(c1.DepartureTime!.Value, 20.0, 1e-6, "C1 End");
        AssertClose(c1.WaitTime, 9.0, 1e-6, "C1 WT");
        AssertClose(c1.ResponseTime, 0.0, 1e-6, "C1 Resp");
    }

    private static void TestDesMm2Priority()
    {
        var config = new SimulationConfig
        {
            Input = new QueueInput { ArrivalRate = 0.35, ServiceRate = 1.0 / 14.0, ServerCount = 2 },
            CustomerCount = 7,
            Discipline = QueueDiscipline.PriorityPreemptive,
            PriorityClassCount = 3,
            FirstArrivalAtZero = true,
            ScriptedCustomers = GetNotesCustomers()
        };

        var snap = new DiscreteEventSimulator().RunToCompletion(config);
        AssertClose(snap.Metrics.W, 22.0, 1e-5, "M/M/2 Priority Avg TAT");
        AssertClose(snap.Metrics.Wq, 8.0, 1e-5, "M/M/2 Priority Avg WT");
        AssertClose(snap.Metrics.AvgResponseTime, 47.0 / 7.0, 1e-5, "M/M/2 Priority Avg Resp");

        AssertClose(snap.ServerSummaries[0].BusyTime, 52.0, 1e-6, "S1 BusyTime");
        AssertClose(snap.ServerSummaries[1].BusyTime, 46.0, 1e-6, "S2 BusyTime");
        AssertClose(snap.ServerSummaries[0].ServiceShare, 52.0 / 98.0, 1e-5, "S1 ServiceShare");
        AssertClose(snap.ServerSummaries[1].ServiceShare, 46.0 / 98.0, 1e-5, "S2 ServiceShare");

        var s1Segs = snap.GanttSegments.Where(s => s.ServerId == 1).ToList();
        AssertTrue(s1Segs.Count == 5, $"Expected 5 Gantt segments on S1, got {s1Segs.Count}");
        AssertTrue(s1Segs[0].IsPreempted && s1Segs[0].CustomerId == 1, "S1 first segment should be preempted C1");
    }

    private static void TestStepModeAndManualQueue()
    {
        var config = new SimulationConfig
        {
            Input = new QueueInput { ArrivalRate = 0.35, ServiceRate = 1.0 / 14.0, ServerCount = 2 },
            CustomerCount = 7,
            Discipline = QueueDiscipline.PriorityPreemptive,
            PriorityClassCount = 3,
            FirstArrivalAtZero = true,
            ScriptedCustomers = GetNotesCustomers()
        };

        var sim = new DiscreteEventSimulator();
        sim.Initialize(config);
        // Step through first 5 arrivals (up to t=9: C3 on S1, C2 on S2; C1 preempted + C4 + C5 in waiting queue = 3)
        for (int i = 0; i < 5; i++) sim.StepNextEvent();

        var midSnap = sim.BuildSnapshot(isStepMode: true);
        AssertTrue(midSnap.WaitingQueue.Count == 3, $"Expected 3 customers waiting at t=9, got {midSnap.WaitingQueue.Count}");

        // Add manual customer P2 with service 5.0
        sim.AddManualCustomer(2, 5.0);
        var afterAdd = sim.BuildSnapshot(isStepMode: true);
        AssertTrue(afterAdd.WaitingQueue.Count == 4, $"Expected 4 waiting after manual add, got {afterAdd.WaitingQueue.Count}");

        // Remove the manual customer
        var manualWaiting = afterAdd.WaitingQueue.First(c => c.IsManual);
        var removed = sim.RemoveCustomerFromQueue(manualWaiting.Id);
        AssertTrue(removed != null && removed.Status == CustomerStatus.Removed, "Removed customer should have Removed status");

        while (sim.StepNextEvent()) { }
        var endSnap = sim.BuildSnapshot(isStepMode: false);
        AssertTrue(endSnap.IsCompleted && endSnap.TotalRemoved == 1 && endSnap.TotalServed == 7, "Expected 7 served and 1 removed");
    }

    private static void TestDistributions()
    {
        var uni = RandomVariateGenerator.CreateUniform(6.0, 12.0, seed: 123);
        var uSamples = Enumerable.Range(0, 10000).Select(_ => uni.Next()).ToList();
        double uMean = uSamples.Average();
        double uVar = uSamples.Average(x => Math.Pow(x - uMean, 2));
        AssertClose(uMean, 9.0, 0.1, "Uniform[6,12] mean");
        AssertClose(uVar, 3.0, 0.15, "Uniform[6,12] variance");

        var pois = new RandomVariateGenerator(DistributionType.Poisson, 2.65, 2.65, seed: 123);
        var pSamples = Enumerable.Range(0, 10000).Select(_ => pois.Next(allowZero: true)).ToList();
        AssertTrue(pSamples.All(x => Math.Abs(x - Math.Round(x)) < 1e-9), "Poisson samples must be integers");
        AssertClose(pSamples.Average(), 2.65, 0.08, "Poisson(2.65) mean");
    }

    private static void TestPoissonCdfStopAndFormulas()
    {
        var table = RandomVariateGenerator.BuildPoissonCdfLookupTable(2.65);
        AssertClose(table[0].CumulativeProb, 0.0707, 1e-4, "Poisson(2.65) x=0 CDF");
        AssertClose(table[1].CumulativeProb, 0.2579, 1e-4, "Poisson(2.65) x=1 CDF");
        AssertClose(table[7].CumulativeProb, 0.9941, 1e-4, "Poisson(2.65) x=7 CDF");
        AssertClose(table[^1].CumulativeProb, 1.0000, 1e-6, "Poisson(2.65) final row stops at CDF=1");
        AssertTrue(table.Count == 12, $"Expected 12 rows (x=0..11) for lambda=2.65, got {table.Count}");

        var config = new SimulationConfig
        {
            Input = new QueueInput
            {
                ArrivalRate = 1.0 / 2.65,
                ServiceRate = 1.0 / 7.45,
                ServerCount = 1,
                ArrivalDistribution = DistributionType.Poisson,
                ServiceDistribution = DistributionType.Exponential
            },
            UsePoissonCdfStop = true,
            StopTime = null,
            FirstArrivalAtZero = true,
            Seed = 99
        };
        var snap = new DiscreteEventSimulator().RunToCompletion(config);
        AssertTrue(snap.TotalGenerated == table.Count, $"Expected {table.Count} customers when CDF=1, got {snap.TotalGenerated}");
        AssertTrue(snap.TotalServed == table.Count, "All Poisson customers should be served");
        AssertTrue(snap.PoissonLookupTable.Count == table.Count, "Snapshot should carry Poisson lookup table");
        AssertTrue(snap.Customers[0].ServiceFormula.Contains("-ln("), "Exponential service trace should record -ln(R) formula");
        foreach (var cust in snap.Customers)
        {
            double roundedSvc = Math.Round(cust.ServiceTime, 1, MidpointRounding.AwayFromZero);
            AssertClose(cust.ServiceTime, roundedSvc, 1e-9, $"{cust.Label} service time should be rounded to 1 decimal");
            AssertClose(cust.ServiceStartTime!.Value + cust.ServiceTime, cust.DepartureTime!.Value, 1e-9, $"{cust.Label} Start + Service == End");
        }
    }

    private static void TestClockStopTime()
    {
        var config = new SimulationConfig
        {
            Input = new QueueInput
            {
                ArrivalRate = 1.0 / 4.0,
                ServiceRate = 1.0 / 3.0,
                ServerCount = 2,
                ArrivalTimeVariance = Math.Pow(6.0 - 2.0, 2) / 12.0,
                ServiceTimeVariance = Math.Pow(5.0 - 1.0, 2) / 12.0,
                ArrivalDistribution = DistributionType.Uniform,
                ServiceDistribution = DistributionType.Uniform
            },
            ArrivalMin = 2.0,
            ArrivalMax = 6.0,
            ServiceMin = 1.0,
            ServiceMax = 5.0,
            StopTime = 40.0,
            UsePoissonCdfStop = false,
            FirstArrivalAtZero = true,
            Seed = 77
        };

        var snap = new DiscreteEventSimulator().RunToCompletion(config);
        AssertTrue(snap.Customers.Count >= 5, "Clock StopTime=40 should generate multiple customers");
        AssertTrue(snap.Customers.All(c => c.ArrivalTime <= 40.0 + 1e-9), "No arrival may exceed StopTime");
        AssertTrue(snap.TotalServed == snap.Customers.Count, "All arrived customers should finish service");
        AssertTrue(snap.Customers[1].ArrivalFormula.Contains('+'), "Uniform arrival trace should record a + (b - a)*R formula");
    }

    private static void TestDefaultWeightedPriority()
    {
        var snap = new DiscreteEventSimulator().RunToCompletion(new SimulationConfig
        {
            Input = new QueueInput { ArrivalRate = 0.2, ServiceRate = 0.5, ServerCount = 1 },
            CustomerCount = 3000,
            Discipline = QueueDiscipline.PriorityNonPreemptive,
            PriorityClassCount = 3,
            PriorityWeights = null,
            Seed = 42
        });

        int p1 = snap.Customers.Count(c => c.Priority == 1);
        int p2 = snap.Customers.Count(c => c.Priority == 2);
        int p3 = snap.Customers.Count(c => c.Priority == 3);
        AssertTrue(p1 < p2 && p2 < p3, $"Expected P1 < P2 < P3 under default weights [1,2,3], got {p1}, {p2}, {p3}");
        AssertClose((double)p1 / snap.Customers.Count, 1.0 / 6.0, 0.03, "P1 weight ~1/6");
        AssertClose((double)p3 / snap.Customers.Count, 3.0 / 6.0, 0.03, "P3 weight ~3/6");
    }

    private static void TestMonteCarloConvergence()
    {
        var input = new QueueInput
        {
            ArrivalRate = 0.8,
            ServiceRate = 0.5,
            ServerCount = 2,
            ArrivalDistribution = DistributionType.Exponential,
            ServiceDistribution = DistributionType.Exponential
        }; // rho = 0.8 / (2*0.5) = 0.8

        var analytical = MMcCalculator.Calculate(input);
        var simSnap = new DiscreteEventSimulator().RunToCompletion(new SimulationConfig
        {
            Input = input,
            CustomerCount = 25000,
            WarmUpCount = 2000,
            Discipline = QueueDiscipline.Fifo,
            Seed = 777
        });

        AssertClose(simSnap.Metrics.Rho, analytical.Rho, 0.03, "M/M/2 Simulated Rho");
        AssertClose(simSnap.Metrics.Wq, analytical.Wq, 0.35, "M/M/2 Simulated Wq");
    }
}
