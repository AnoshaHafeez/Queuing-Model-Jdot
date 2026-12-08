using System.IO;
using System.Linq;
using Microsoft.Win32;
using OxyPlot;
using OxyPlot.Axes;
using OxyPlot.Series;
using OxyPlot.Wpf;
using JSimulator.Core.Analytical;
using JSimulator.Core.Models;
using JSimulator.Core.Reporting;
using JSimulator.App.Services;

namespace JSimulator.App.ViewModels;

public class CalculatorViewModel : ViewModelBase
{
    public IReadOnlyList<string> AvailableModels => AnalyticalCalculatorFactory.AllModelTypes;

    private string _selectedModel = "M/M/1";
    public string SelectedModel
    {
        get => _selectedModel;
        set
        {
            if (SetProperty(ref _selectedModel, value))
            {
                if (!IsMultiServerModel)
                {
                    _serverCount = 1;
                    OnPropertyChanged(nameof(ServerCount));
                }
                else if (_serverCount < 2)
                {
                    _serverCount = 2;
                    OnPropertyChanged(nameof(ServerCount));
                }

                OnPropertyChanged(nameof(IsMultiServerModel));
                OnPropertyChanged(nameof(NeedsServiceVariance));
                OnPropertyChanged(nameof(NeedsArrivalVariance));
                Recalculate();
            }
        }
    }

    public bool IsMultiServerModel => AnalyticalCalculatorFactory.IsMultiServer(SelectedModel);
    public bool NeedsServiceVariance => SelectedModel is "M/G/1" or "G/G/1" or "M/G/c" or "G/G/c";
    public bool NeedsArrivalVariance => SelectedModel is "G/G/1" or "G/G/c";

    private int _serverCount = 1;
    public int ServerCount
    {
        get => _serverCount;
        set
        {
            int sanitized = Math.Max(1, value);
            if (SetProperty(ref _serverCount, sanitized)) Recalculate();
        }
    }

    private bool _useMeanTimes = true;
    /// <summary>When true, user inputs mean interarrival/service times (1/λ, 1/μ) instead of rates.</summary>
    public bool UseMeanTimes
    {
        get => _useMeanTimes;
        set
        {
            if (SetProperty(ref _useMeanTimes, value))
            {
                OnPropertyChanged(nameof(UseRates));
                SyncMeansFromRates();
            }
        }
    }
    public bool UseRates => !UseMeanTimes;

    private double _arrivalRate = 1.0 / 15.9563;
    public double ArrivalRate
    {
        get => _arrivalRate;
        set
        {
            if (SetProperty(ref _arrivalRate, value))
            {
                if (value > 0)
                {
                    _meanInterarrivalTime = 1.0 / value;
                    OnPropertyChanged(nameof(MeanInterarrivalTime));
                }
                Recalculate();
            }
        }
    }

    private double _serviceRate = 1.0 / 11.9140;
    public double ServiceRate
    {
        get => _serviceRate;
        set
        {
            if (SetProperty(ref _serviceRate, value))
            {
                if (value > 0)
                {
                    _meanServiceTime = 1.0 / value;
                    OnPropertyChanged(nameof(MeanServiceTime));
                }
                Recalculate();
            }
        }
    }

    private double _meanInterarrivalTime = 15.9563;
    public double MeanInterarrivalTime
    {
        get => _meanInterarrivalTime;
        set
        {
            if (SetProperty(ref _meanInterarrivalTime, value))
            {
                if (value > 0)
                {
                    _arrivalRate = 1.0 / value;
                    OnPropertyChanged(nameof(ArrivalRate));
                }
                Recalculate();
            }
        }
    }

    private double _meanServiceTime = 11.9140;
    public double MeanServiceTime
    {
        get => _meanServiceTime;
        set
        {
            if (SetProperty(ref _meanServiceTime, value))
            {
                if (value > 0)
                {
                    _serviceRate = 1.0 / value;
                    OnPropertyChanged(nameof(ServiceRate));
                }
                Recalculate();
            }
        }
    }

    private bool _useUniformService;
    public bool UseUniformService
    {
        get => _useUniformService;
        set
        {
            if (SetProperty(ref _useUniformService, value))
            {
                if (value) ApplyUniformService();
                OnPropertyChanged(nameof(ShowDirectServiceVariance));
            }
        }
    }
    public bool ShowDirectServiceVariance => NeedsServiceVariance && !UseUniformService;

    private double _serviceMin = 6.0;
    public double ServiceMin
    {
        get => _serviceMin;
        set { if (SetProperty(ref _serviceMin, value) && UseUniformService) ApplyUniformService(); }
    }

    private double _serviceMax = 12.0;
    public double ServiceMax
    {
        get => _serviceMax;
        set { if (SetProperty(ref _serviceMax, value) && UseUniformService) ApplyUniformService(); }
    }

    private bool _useUniformArrival;
    public bool UseUniformArrival
    {
        get => _useUniformArrival;
        set
        {
            if (SetProperty(ref _useUniformArrival, value))
            {
                if (value) ApplyUniformArrival();
                OnPropertyChanged(nameof(ShowDirectArrivalVariance));
            }
        }
    }
    public bool ShowDirectArrivalVariance => NeedsArrivalVariance && !UseUniformArrival;

    private double _arrivalMin = 4.0;
    public double ArrivalMin
    {
        get => _arrivalMin;
        set { if (SetProperty(ref _arrivalMin, value) && UseUniformArrival) ApplyUniformArrival(); }
    }

    private double _arrivalMax = 10.0;
    public double ArrivalMax
    {
        get => _arrivalMax;
        set { if (SetProperty(ref _arrivalMax, value) && UseUniformArrival) ApplyUniformArrival(); }
    }

    private double _serviceTimeVariance = 143.5978;
    public double ServiceTimeVariance { get => _serviceTimeVariance; set { if (SetProperty(ref _serviceTimeVariance, value)) Recalculate(); } }

    private double _arrivalTimeVariance = 255.9709;
    public double ArrivalTimeVariance { get => _arrivalTimeVariance; set { if (SetProperty(ref _arrivalTimeVariance, value)) Recalculate(); } }

    private string? _errorMessage;
    public string? ErrorMessage { get => _errorMessage; private set => SetProperty(ref _errorMessage, value); }

    public bool HasError => !string.IsNullOrEmpty(ErrorMessage);

    private QueueMetrics _metrics = new();
    public QueueMetrics Metrics { get => _metrics; private set => SetProperty(ref _metrics, value); }

    public PlotModel SensitivityPlot { get; } = new();

    private string? _reportStatus;
    public string? ReportStatus { get => _reportStatus; private set => SetProperty(ref _reportStatus, value); }

    private string? _dataImportSummary = "J. Data.pdf baseline loaded (500 records, 20 days): Confirmed M/M/1 (c=1, Ca²=1.005, Cs²=1.012, 1/λ=15.96 min, 1/μ=11.91 min).";
    public string? DataImportSummary { get => _dataImportSummary; private set => SetProperty(ref _dataImportSummary, value); }
    public bool HasDataImportSummary => !string.IsNullOrEmpty(DataImportSummary);

    private bool _usesImportedMinuteData = true;
    public string TimeUnitLabel => _usesImportedMinuteData ? "minutes" : SettingsService.Instance.TimeUnitLabel;

    public RelayCommand ExportReportCommand { get; }
    public RelayCommand ImportDataCommand { get; }

    public CalculatorViewModel()
    {
        ExportReportCommand = new RelayCommand(ExportReport, () => !HasError);
        ImportDataCommand = new RelayCommand(ImportExcelData);
        BuildPlotSkeleton();
        Recalculate();

        SettingsService.Instance.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SettingsService.DecimalPlaces))
                OnPropertyChanged(nameof(Metrics));
            if (e.PropertyName == nameof(SettingsService.TimeUnitLabel) && !_usesImportedMinuteData)
                OnPropertyChanged(nameof(TimeUnitLabel));
        };
    }

    private void SyncMeansFromRates()
    {
        if (_arrivalRate > 0) _meanInterarrivalTime = 1.0 / _arrivalRate;
        if (_serviceRate > 0) _meanServiceTime = 1.0 / _serviceRate;
        OnPropertyChanged(nameof(MeanInterarrivalTime));
        OnPropertyChanged(nameof(MeanServiceTime));
    }

    private void ApplyUniformService()
    {
        double mean = (ServiceMin + ServiceMax) / 2.0;
        double variance = Math.Pow(ServiceMax - ServiceMin, 2) / 12.0;
        if (mean > 0)
        {
            _meanServiceTime = mean;
            _serviceRate = 1.0 / mean;
            OnPropertyChanged(nameof(MeanServiceTime));
            OnPropertyChanged(nameof(ServiceRate));
        }
        _serviceTimeVariance = variance;
        OnPropertyChanged(nameof(ServiceTimeVariance));
        Recalculate();
    }

    private void ApplyUniformArrival()
    {
        double mean = (ArrivalMin + ArrivalMax) / 2.0;
        double variance = Math.Pow(ArrivalMax - ArrivalMin, 2) / 12.0;
        if (mean > 0)
        {
            _meanInterarrivalTime = mean;
            _arrivalRate = 1.0 / mean;
            OnPropertyChanged(nameof(MeanInterarrivalTime));
            OnPropertyChanged(nameof(ArrivalRate));
        }
        _arrivalTimeVariance = variance;
        OnPropertyChanged(nameof(ArrivalTimeVariance));
        Recalculate();
    }

    private void ImportExcelData()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Import J. Data queue timestamps",
            Filter = "Excel workbooks (*.xlsx;*.xls)|*.xlsx;*.xls|All files (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false
        };
        if (dialog.ShowDialog() != true) return;

        try
        {
            var imported = QueueExcelDataImporter.Import(dialog.FileName);

            _arrivalRate = imported.ArrivalRate;
            _serviceRate = imported.ServiceRate;
            _arrivalTimeVariance = imported.ArrivalTimeVariance;
            _serviceTimeVariance = imported.ServiceTimeVariance;
            _usesImportedMinuteData = true;
            _useUniformArrival = false;
            _useUniformService = false;

            SyncMeansFromRates();
            OnPropertyChanged(nameof(ArrivalRate));
            OnPropertyChanged(nameof(ServiceRate));
            OnPropertyChanged(nameof(ArrivalTimeVariance));
            OnPropertyChanged(nameof(ServiceTimeVariance));
            OnPropertyChanged(nameof(TimeUnitLabel));
            OnPropertyChanged(nameof(UseUniformArrival));
            OnPropertyChanged(nameof(UseUniformService));
            OnPropertyChanged(nameof(ShowDirectArrivalVariance));
            OnPropertyChanged(nameof(ShowDirectServiceVariance));

            SelectedModel = ServerCount > 1 ? "G/G/c" : "G/G/1";
            Recalculate();

            DataImportSummary =
                $"Imported {imported.RecordCount} records and {imported.InterarrivalIntervalCount} same-day arrival gaps. " +
                "Rates are customers/minute; time results and variances are in minutes and minutes².";
            OnPropertyChanged(nameof(HasDataImportSummary));

            ImportedQueueProfile.Instance.Publish(imported);
        }
        catch (Exception ex)
        {
            DataImportSummary = null;
            OnPropertyChanged(nameof(HasDataImportSummary));
            ErrorMessage = $"Excel import failed: {ex.Message}";
            OnPropertyChanged(nameof(HasError));
        }
    }

    private void ExportReport()
    {
        try
        {
            var defaultFolder = SettingsService.Instance.DefaultExportFolder;
            var dialog = new SaveFileDialog
            {
                Filter = "PDF Report (*.pdf)|*.pdf",
                FileName = $"QueueReport_{SelectedModel.Replace('/', '-')}_{DateTime.Now:yyyyMMdd_HHmm}.pdf",
                InitialDirectory = !string.IsNullOrEmpty(defaultFolder) && Directory.Exists(defaultFolder) ? defaultFolder : string.Empty
            };
            if (dialog.ShowDialog() != true) return;

            var input = BuildInput(ArrivalRate);
            byte[]? chartBytes = null;
            try
            {
                chartBytes = ExportChartForPrint(SensitivityPlot);
            }
            catch
            {
                // Best-effort chart embedding
            }

            var data = new ReportData
            {
                Title = $"{Metrics.ModelName} Queueing Analysis",
                Input = input,
                Results = new List<QueueMetrics> { Metrics },
                ChartImage = chartBytes,
                ChartCaption = "Lq vs. traffic intensity (ρ), current input highlighted."
            };

            ReportGenerator.GenerateToFile(data, dialog.FileName);
            ReportStatus = $"Report saved to {dialog.FileName}";
        }
        catch (Exception ex)
        {
            ReportStatus = $"Failed to generate report: {ex.Message}";
        }
    }

    private static byte[] ExportChartForPrint(PlotModel model)
    {
        var originalBackground = model.Background;
        var originalText = model.TextColor;
        var originalBorder = model.PlotAreaBorderColor;
        var originalGridlines = model.Axes.Select(a => a.MajorGridlineColor).ToList();

        model.Background = OxyColors.White;
        model.TextColor = OxyColor.FromRgb(0x1A, 0x1F, 0x2E);
        model.PlotAreaBorderColor = OxyColor.FromRgb(0xE3, 0xE7, 0xF1);
        foreach (var axis in model.Axes) axis.MajorGridlineColor = OxyColor.FromRgb(0xF0, 0xF1, 0xF6);
        model.InvalidatePlot(false);

        try
        {
            using var stream = new MemoryStream();
            var exporter = new PngExporter { Width = 900, Height = 500 };
            exporter.Export(model, stream);
            return stream.ToArray();
        }
        finally
        {
            model.Background = originalBackground;
            model.TextColor = originalText;
            model.PlotAreaBorderColor = originalBorder;
            for (int i = 0; i < model.Axes.Count; i++) model.Axes[i].MajorGridlineColor = originalGridlines[i];
            model.InvalidatePlot(false);
        }
    }

    private QueueInput BuildInput(double arrivalRate)
    {
        int effectiveC = IsMultiServerModel ? Math.Max(1, ServerCount) : 1;
        return new QueueInput
        {
            ArrivalRate = arrivalRate,
            ServiceRate = ServiceRate,
            ServerCount = effectiveC,
            ServiceTimeVariance = SelectedModel is "M/M/1" or "M/M/c"
                ? (ServiceRate > 0 ? Math.Pow(1.0 / ServiceRate, 2) : 0.0)
                : ServiceTimeVariance,
            ArrivalTimeVariance = SelectedModel is "M/M/1" or "M/G/1" or "M/M/c" or "M/G/c"
                ? (arrivalRate > 0 ? Math.Pow(1.0 / arrivalRate, 2) : 0.0)
                : ArrivalTimeVariance
        };
    }

    private QueueMetrics CalculateFor(QueueInput input) =>
        AnalyticalCalculatorFactory.Calculate(SelectedModel, input);

    private void Recalculate()
    {
        try
        {
            if (UseUniformService && ServiceMax < ServiceMin)
            {
                ErrorMessage = "Service Uniform Max (b) must be >= Min (a).";
                OnPropertyChanged(nameof(HasError));
                RelayCommand.RaiseCanExecuteChanged();
                return;
            }
            if (UseUniformArrival && ArrivalMax < ArrivalMin)
            {
                ErrorMessage = "Arrival Uniform Max (b) must be >= Min (a).";
                OnPropertyChanged(nameof(HasError));
                RelayCommand.RaiseCanExecuteChanged();
                return;
            }

            var input = BuildInput(ArrivalRate);
            var error = input.Validate();
            if (error != null)
            {
                ErrorMessage = error;
                OnPropertyChanged(nameof(HasError));
                RelayCommand.RaiseCanExecuteChanged();
                return;
            }

            Metrics = CalculateFor(input);
            ErrorMessage = null;
            OnPropertyChanged(nameof(HasError));
            RelayCommand.RaiseCanExecuteChanged();
            UpdateSensitivityPlot();
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
            OnPropertyChanged(nameof(HasError));
            RelayCommand.RaiseCanExecuteChanged();
        }
    }

    private void BuildPlotSkeleton()
    {
        SensitivityPlot.Title = "Queue Length (Lq) vs. Traffic Intensity (ρ)";
        Theming.ChartTheme.Apply(SensitivityPlot);

        SensitivityPlot.Axes.Add(new LinearAxis
        {
            Position = AxisPosition.Bottom,
            Title = "ρ (utilization)",
            Minimum = 0,
            Maximum = 1,
            MajorGridlineStyle = LineStyle.Solid,
            MajorGridlineColor = Theming.ChartTheme.GridlineColor
        });
        SensitivityPlot.Axes.Add(new LinearAxis
        {
            Position = AxisPosition.Left,
            Title = "Lq (expected customers waiting)",
            Minimum = 0,
            MajorGridlineStyle = LineStyle.Solid,
            MajorGridlineColor = Theming.ChartTheme.GridlineColor
        });

        SensitivityPlot.Series.Add(new LineSeries
        {
            Title = "Lq",
            Color = Theming.ChartTheme.Accent,
            StrokeThickness = 3,
            MarkerType = MarkerType.None
        });

        SensitivityPlot.Series.Add(new ScatterSeries
        {
            Title = "Current input",
            MarkerType = MarkerType.Circle,
            MarkerSize = 7,
            MarkerFill = Theming.ChartTheme.Danger
        });
    }

    private void UpdateSensitivityPlot()
    {
        var line = (LineSeries)SensitivityPlot.Series[0];
        var point = (ScatterSeries)SensitivityPlot.Series[1];
        line.Points.Clear();
        point.Points.Clear();

        int effectiveC = IsMultiServerModel ? Math.Max(1, ServerCount) : 1;
        for (double rho = 0.05; rho <= 0.95; rho += 0.02)
        {
            double lambda = rho * effectiveC * ServiceRate;
            try
            {
                var input = BuildInput(lambda);
                if (input.Validate() != null) continue;
                var metrics = CalculateFor(input);
                line.Points.Add(new DataPoint(rho, metrics.Lq));
            }
            catch
            {
                // Skip unstable/invalid points
            }
        }

        point.Points.Add(new ScatterPoint(Metrics.Rho, Metrics.Lq));
        SensitivityPlot.InvalidatePlot(true);
    }
}
