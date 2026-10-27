using OxyPlot;
using OxyPlot.Axes;
using OxyPlot.Series;
using JSimulator.Core.Models;
using System.Collections.ObjectModel;

namespace JSimulator.App.ViewModels;

/// <summary>
/// Presents the latest discrete-event run beside its G/G/1 analytical reference.
/// The report reads the Simulation view rather than owning another set of inputs,
/// so both values always describe the same experiment.
/// </summary>
public class ReportViewModel : ViewModelBase
{
    private readonly SimulationViewModel _simulation;

    public ObservableCollection<ReportMetricRow> MetricRows { get; } = [];
    public PlotModel ComparisonPlot { get; } = new();
    public bool HasSimulationResult => _simulation.HasResult;
    public bool HasNoSimulationResult => !HasSimulationResult;
    public int CustomersSimulated => _simulation.CustomerCount;
    public int WarmUpCustomersDiscarded => _simulation.WarmUpCount;

    public ReportViewModel(SimulationViewModel simulation)
    {
        _simulation = simulation;
        BuildPlotSkeleton();
        RefreshReport();
        _simulation.PropertyChanged += SimulationPropertyChanged;
    }

    private void SimulationPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SimulationViewModel.HasResult) or
            nameof(SimulationViewModel.SimulatedMetrics) or
            nameof(SimulationViewModel.AnalyticalReference) or
            nameof(SimulationViewModel.CustomerCount) or
            nameof(SimulationViewModel.WarmUpCount))
        {
            RefreshReport();
        }
    }

    private void BuildPlotSkeleton()
    {
        ComparisonPlot.Title = "Analytical and simulated results";
        Theming.ChartTheme.Apply(ComparisonPlot);

        ComparisonPlot.Axes.Add(new CategoryAxis
        {
            Position = AxisPosition.Left,
            Title = "Performance measure",
            Labels = { "Utilization", "L", "Lq", "W", "Wq" }
        });
        ComparisonPlot.Axes.Add(new LinearAxis
        {
            Position = AxisPosition.Bottom,
            Title = "Measured value",
            Minimum = 0,
            MajorGridlineStyle = LineStyle.Solid,
            MajorGridlineColor = Theming.ChartTheme.GridlineColor
        });

        ComparisonPlot.Series.Add(new BarSeries { Title = "Analytical", FillColor = Theming.ChartTheme.Accent });
        ComparisonPlot.Series.Add(new BarSeries { Title = "Simulated", FillColor = Theming.ChartTheme.Success });
    }

    private void RefreshReport()
    {
        MetricRows.Clear();
        var analyticalSeries = (BarSeries)ComparisonPlot.Series[0];
        var simulatedSeries = (BarSeries)ComparisonPlot.Series[1];
        analyticalSeries.Items.Clear();
        simulatedSeries.Items.Clear();

        if (HasSimulationResult)
        {
            QueueMetrics analytical = _simulation.AnalyticalReference;
            QueueMetrics simulated = _simulation.SimulatedMetrics;

            AddMetric("Utilization (ρ)", "Share of capacity", analytical.Rho, simulated.Rho, "P2");
            AddMetric("Average in system (L)", "Customers", analytical.L, simulated.L, "N4");
            AddMetric("Average in queue (Lq)", "Customers", analytical.Lq, simulated.Lq, "N4");
            AddMetric("Time in system (W)", "Time units", analytical.W, simulated.W, "N4");
            AddMetric("Queue wait (Wq)", "Time units", analytical.Wq, simulated.Wq, "N4");
        }

        OnPropertyChanged(nameof(HasSimulationResult));
        OnPropertyChanged(nameof(HasNoSimulationResult));
        OnPropertyChanged(nameof(CustomersSimulated));
        OnPropertyChanged(nameof(WarmUpCustomersDiscarded));
        ComparisonPlot.InvalidatePlot(true);
    }

    private void AddMetric(string metric, string unit, double analytical, double simulated, string format)
    {
        double difference = simulated - analytical;
        double relativeDifference = analytical == 0 ? 0 : difference / analytical;
        MetricRows.Add(new ReportMetricRow(
            metric,
            unit,
            analytical.ToString(format),
            simulated.ToString(format),
            $"{difference.ToString("+0.0000;-0.0000;0.0000")} ({relativeDifference.ToString("+0.0%;-0.0%;0.0%")})"));

        ((BarSeries)ComparisonPlot.Series[0]).Items.Add(new BarItem(analytical));
        ((BarSeries)ComparisonPlot.Series[1]).Items.Add(new BarItem(simulated));
    }
}

public record ReportMetricRow(string Metric, string Unit, string Analytical, string Simulated, string Difference);
