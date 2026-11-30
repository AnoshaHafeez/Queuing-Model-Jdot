using OxyPlot;
using OxyPlot.Axes;
using OxyPlot.Series;
using JSimulator.Core.Models;
using System.Collections.ObjectModel;

namespace JSimulator.App.ViewModels;

/// <summary>
/// Presents the latest discrete-event run beside its analytical reference
/// (M/M/1, M/G/1, G/G/1, M/M/c, M/G/c, or G/G/c).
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
    public string AnalyticalModelLabel => string.IsNullOrWhiteSpace(_simulation.AnalyticalReference.ModelName)
        ? "Analytical"
        : _simulation.AnalyticalReference.ModelName;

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
        ComparisonPlot.Title = "Analytical vs. Simulated Results";
        Theming.ChartTheme.Apply(ComparisonPlot);

        ComparisonPlot.Axes.Add(new CategoryAxis
        {
            Position = AxisPosition.Left,
            Title = "Performance measure",
            Labels = { "Utilization", "Idle %", "L", "Lq", "W (TAT)", "Wq", "Resp. Time" }
        });
        ComparisonPlot.Axes.Add(new LinearAxis
        {
            Position = AxisPosition.Bottom,
            Title = "Measured value",
            Minimum = 0,
            MajorGridlineStyle = LineStyle.Solid,
            MajorGridlineColor = Theming.ChartTheme.GridlineColor
        });

        ComparisonPlot.Series.Add(new BarSeries { Title = "Analytical (Tabulated)", FillColor = Theming.ChartTheme.Accent });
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
            bool hasAnalytical = !string.IsNullOrEmpty(analytical.ModelName) && analytical.Rho < 1.0;

            AddMetric("Utilization (ρ)", "Share of server capacity", hasAnalytical ? analytical.Rho : double.NaN, simulated.Rho, "P2");
            AddMetric("Idle Time (1 - ρ)", "Share of idle capacity", hasAnalytical ? analytical.IdleProportion : double.NaN, simulated.IdleProportion, "P2");
            AddMetric("Average in system (L)", "Customers", hasAnalytical ? analytical.L : double.NaN, simulated.L, "N4");
            AddMetric("Average in queue (Lq)", "Customers", hasAnalytical ? analytical.Lq : double.NaN, simulated.Lq, "N4");
            AddMetric("Turnaround / Time in system (W)", "Time units", hasAnalytical ? analytical.W : double.NaN, simulated.W, "N4");
            AddMetric("Queue wait (Wq)", "Time units", hasAnalytical ? analytical.Wq : double.NaN, simulated.Wq, "N4");
            AddMetric("Avg Response Time", "First start − Arrival", hasAnalytical ? analytical.AvgResponseTime : double.NaN, simulated.AvgResponseTime, "N4");
        }

        OnPropertyChanged(nameof(HasSimulationResult));
        OnPropertyChanged(nameof(HasNoSimulationResult));
        OnPropertyChanged(nameof(CustomersSimulated));
        OnPropertyChanged(nameof(WarmUpCustomersDiscarded));
        OnPropertyChanged(nameof(AnalyticalModelLabel));
        ComparisonPlot.InvalidatePlot(true);
    }

    private void AddMetric(string metric, string unit, double analytical, double simulated, string format)
    {
        bool validAnalytical = !double.IsNaN(analytical) && !double.IsInfinity(analytical);
        string analyticalText = validAnalytical ? analytical.ToString(format) : "Unstable (ρ≥1)";
        string diffText;
        if (validAnalytical)
        {
            double difference = simulated - analytical;
            double relativeDifference = analytical == 0 ? 0 : difference / analytical;
            diffText = $"{difference:+0.0000;-0.0000;0.0000} ({relativeDifference:+0.0%;-0.0%;0.0%})";
        }
        else
        {
            diffText = "—";
        }

        MetricRows.Add(new ReportMetricRow(
            metric,
            unit,
            analyticalText,
            simulated.ToString(format),
            diffText));

        ((BarSeries)ComparisonPlot.Series[0]).Items.Add(new BarItem(validAnalytical ? analytical : 0.0));
        ((BarSeries)ComparisonPlot.Series[1]).Items.Add(new BarItem(simulated));
    }
}

public record ReportMetricRow(string Metric, string Unit, string Analytical, string Simulated, string Difference);
