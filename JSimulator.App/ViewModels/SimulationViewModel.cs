using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using System.Windows.Threading;
using Microsoft.Win32;
using OxyPlot;
using OxyPlot.Axes;
using OxyPlot.Series;
using OxyPlot.Wpf;
using JSimulator.Core.Analytical;
using JSimulator.Core.Models;
using JSimulator.Core.Reporting;
using JSimulator.Core.Simulation;
using JSimulator.App.Services;

namespace JSimulator.App.ViewModels;

public class SimulationViewModel : ViewModelBase
{
    public IReadOnlyList<DistributionType> AvailableArrivalDistributions { get; } =
        Enum.GetValues<DistributionType>();

    public IReadOnlyList<DistributionType> AvailableServiceDistributions { get; } =
        new[]
        {
            DistributionType.Exponential,
            DistributionType.Uniform,
            DistributionType.Normal,
            DistributionType.Gamma,
            DistributionType.Deterministic
        };

    public IReadOnlyList<string> AvailableDisciplines { get; } =
        new[]
        {
            "FIFO (No Priority)",
            "Priority (Non-Preemptive)",
            "Priority (Preemptive)"
        };

    public IReadOnlyList<string> StatusFilterOptions { get; } =
        new[] { "All Statuses", "Generated", "InQueue", "InService", "Preempted", "Served", "Removed" };

    public IReadOnlyList<int> AvailablePriorityClasses { get; } = new[] { 2, 3, 4, 5 };

    private readonly DiscreteEventSimulator _simulator = new();
    private readonly DispatcherTimer _autoPlayTimer;

    // --- Left Sidebar Parameters (Defaulted to J. Data.pdf M/M/1) ---
    private int _serverCount = 1;
    public int ServerCount
    {
        get => _serverCount;
        set
        {
            int sanitized = Math.Max(1, value);
            if (SetProperty(ref _serverCount, sanitized))
            {
                OnPropertyChanged(nameof(GanttServerCount));
                OnPropertyChanged(nameof(ShowServerColumn));
            }
        }
    }

    private string _selectedDiscipline = "FIFO (No Priority)";
    public string SelectedDiscipline
    {
        get => _selectedDiscipline;
        set
        {
            if (SetProperty(ref _selectedDiscipline, value))
            {
                OnPropertyChanged(nameof(HasPriority));
                OnPropertyChanged(nameof(ShowPriorityColumn));
                OnPropertyChanged(nameof(DisciplineEnum));
            }
        }
    }

    public bool HasPriority => SelectedDiscipline != "FIFO (No Priority)";
    public bool ShowPriorityColumn => Snapshot?.HasPriority ?? HasPriority;
    public bool ShowServerColumn => (Snapshot?.Metrics.ServerCount ?? ServerCount) > 1;

    public QueueDiscipline DisciplineEnum => SelectedDiscipline switch
    {
        "Priority (Non-Preemptive)" => QueueDiscipline.PriorityNonPreemptive,
        "Priority (Preemptive)" => QueueDiscipline.PriorityPreemptive,
        _ => QueueDiscipline.Fifo
    };

    private int _priorityClassCount = 3;
    public int PriorityClassCount
    {
        get => _priorityClassCount;
        set
        {
            int clamped = Math.Clamp(value, 2, 5);
            if (SetProperty(ref _priorityClassCount, clamped))
            {
                RebuildPriorityChoices();
                OnPropertyChanged(nameof(ManualPriority));
            }
        }
    }

    private bool _useMeanTimes = true;
    public bool UseMeanTimes
    {
        get => _useMeanTimes;
        set
        {
            if (SetProperty(ref _useMeanTimes, value))
            {
                OnPropertyChanged(nameof(UseRates));
                OnPropertyChanged(nameof(ShowArrivalRateBox));
                OnPropertyChanged(nameof(ShowArrivalMeanBox));
                OnPropertyChanged(nameof(ShowServiceRateOrMean));
                OnPropertyChanged(nameof(ShowServiceRateBox));
                OnPropertyChanged(nameof(ShowServiceMeanBox));
            }
        }
    }
    public bool UseRates => !UseMeanTimes;

    private DistributionType _arrivalDistribution = DistributionType.Poisson;
    public DistributionType ArrivalDistribution
    {
        get => _arrivalDistribution;
        set
        {
            if (SetProperty(ref _arrivalDistribution, value))
            {
                OnPropertyChanged(nameof(IsArrivalPoisson));
                OnPropertyChanged(nameof(IsArrivalUniform));
                OnPropertyChanged(nameof(UsesClockStopTime));
                OnPropertyChanged(nameof(NeedsArrivalVariance));
                OnPropertyChanged(nameof(ShowArrivalRateBox));
                OnPropertyChanged(nameof(ShowArrivalMeanBox));
                OnPropertyChanged(nameof(ShowRateMeanToggle));
                OnPropertyChanged(nameof(ArrivalHelperText));
            }
        }
    }

    private DistributionType _serviceDistribution = DistributionType.Exponential;
    public DistributionType ServiceDistribution
    {
        get => _serviceDistribution;
        set
        {
            if (SetProperty(ref _serviceDistribution, value))
            {
                OnPropertyChanged(nameof(IsServiceUniform));
                OnPropertyChanged(nameof(NeedsServiceVariance));
                OnPropertyChanged(nameof(ShowServiceRateOrMean));
                OnPropertyChanged(nameof(ShowServiceRateBox));
                OnPropertyChanged(nameof(ShowServiceMeanBox));
                OnPropertyChanged(nameof(ShowRateMeanToggle));
                OnPropertyChanged(nameof(ServiceHelperText));
            }
        }
    }

    public bool IsArrivalPoisson => ArrivalDistribution == DistributionType.Poisson;
    public bool IsArrivalUniform => ArrivalDistribution == DistributionType.Uniform;
    public bool UsesClockStopTime => !IsArrivalPoisson;
    public bool IsServiceUniform => ServiceDistribution == DistributionType.Uniform;
    public bool NeedsArrivalVariance => ArrivalDistribution is DistributionType.Normal or DistributionType.Gamma;
    public bool NeedsServiceVariance => ServiceDistribution is DistributionType.Normal or DistributionType.Gamma;
    public bool ShowArrivalRateBox => !IsArrivalUniform && !IsArrivalPoisson && UseRates;
    public bool ShowArrivalMeanBox => !IsArrivalUniform && !IsArrivalPoisson && UseMeanTimes;
    public bool ShowServiceRateOrMean => !IsServiceUniform;
    public bool ShowServiceRateBox => !IsServiceUniform && UseRates;
    public bool ShowServiceMeanBox => !IsServiceUniform && UseMeanTimes;
    public bool ShowRateMeanToggle => (!IsArrivalUniform && !IsArrivalPoisson) || !IsServiceUniform;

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
                OnPropertyChanged(nameof(ArrivalHelperText));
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
                OnPropertyChanged(nameof(ArrivalHelperText));
            }
        }
    }

    private double _arrivalMin = 2.0;
    public double ArrivalMin
    {
        get => _arrivalMin;
        set
        {
            if (SetProperty(ref _arrivalMin, value))
                OnPropertyChanged(nameof(ArrivalHelperText));
        }
    }

    private double _arrivalMax = 6.0;
    public double ArrivalMax
    {
        get => _arrivalMax;
        set
        {
            if (SetProperty(ref _arrivalMax, value))
                OnPropertyChanged(nameof(ArrivalHelperText));
        }
    }

    private double _arrivalTimeVariance = 255.9709;
    public double ArrivalTimeVariance
    {
        get => _arrivalTimeVariance;
        set
        {
            if (SetProperty(ref _arrivalTimeVariance, value))
                OnPropertyChanged(nameof(ArrivalHelperText));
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
                OnPropertyChanged(nameof(ServiceHelperText));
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
                OnPropertyChanged(nameof(ServiceHelperText));
            }
        }
    }

    private double _serviceMin = 3.0;
    public double ServiceMin
    {
        get => _serviceMin;
        set
        {
            if (SetProperty(ref _serviceMin, value))
                OnPropertyChanged(nameof(ServiceHelperText));
        }
    }

    private double _serviceMax = 7.0;
    public double ServiceMax
    {
        get => _serviceMax;
        set
        {
            if (SetProperty(ref _serviceMax, value))
                OnPropertyChanged(nameof(ServiceHelperText));
        }
    }

    private double _serviceTimeVariance = 143.5978;
    public double ServiceTimeVariance
    {
        get => _serviceTimeVariance;
        set
        {
            if (SetProperty(ref _serviceTimeVariance, value))
                OnPropertyChanged(nameof(ServiceHelperText));
        }
    }

    public string ArrivalHelperText => FormatDistributionFormulaText(
        ArrivalDistribution, "λ", ArrivalRate, MeanInterarrivalTime, ArrivalMin, ArrivalMax, ArrivalTimeVariance);

    public string ServiceHelperText => FormatDistributionFormulaText(
        ServiceDistribution, "μ", ServiceRate, MeanServiceTime, ServiceMin, ServiceMax, ServiceTimeVariance);

    private static string FormatDistributionFormulaText(
        DistributionType dist,
        string rateSymbol,
        double rate,
        double mean,
        double min,
        double max,
        double variance) => dist switch
    {
        DistributionType.Poisson =>
            $"P(x) = e^(-{mean:F2})·{mean:F2}^x / x!  |  CDF lookup stops at 1.0000",
        DistributionType.Exponential =>
            $"X = -ln(R) / {rateSymbol} = -{mean:F2}·ln(R)  ({rateSymbol} = {rate:F4}/min)",
        DistributionType.Uniform =>
            $"X = a + (b - a)·R  |  Mean = {(min + max) / 2.0:F2}, σ² = {Math.Pow(Math.Max(0, max - min), 2) / 12.0:F3}",
        DistributionType.Normal =>
            $"X = mean + Z·σ, Z = √(-2ln R₁)·cos(2πR₂)  (mean = {mean:F2}, σ = {Math.Sqrt(Math.Max(0, variance)):F2})",
        DistributionType.Gamma when variance > 0 =>
            $"X = θ·Gamma(k)  (k = mean²/σ² = {mean * mean / variance:F2}, θ = σ²/mean = {variance / Math.Max(1e-9, mean):F2})",
        DistributionType.Gamma =>
            $"X = θ·Gamma(k)  (enter σ² > 0; mean = {mean:F2})",
        DistributionType.Deterministic =>
            $"X = constant = {mean:F2}  (σ² = 0, {rateSymbol} = {rate:F4}/min)",
        _ => $"{rateSymbol} = {rate:F4}/min  |  Mean = {mean:F2} min"
    };

    private double _stopTime = 420.0;
    public double StopTime
    {
        get => _stopTime;
        set => SetProperty(ref _stopTime, Math.Max(0.1, value));
    }

    private bool _firstArrivalAtZero = true;
    public bool FirstArrivalAtZero { get => _firstArrivalAtZero; set => SetProperty(ref _firstArrivalAtZero, value); }

    // --- Runtime & UI State ---
    private bool _isRunning;
    public bool IsRunning
    {
        get => _isRunning;
        private set
        {
            if (SetProperty(ref _isRunning, value))
                RefreshCommandStates();
        }
    }

    private bool _isAutoPlaying;
    public bool IsAutoPlaying
    {
        get => _isAutoPlaying;
        private set
        {
            if (SetProperty(ref _isAutoPlaying, value))
            {
                OnPropertyChanged(nameof(AutoPlayButtonText));
                OnPropertyChanged(nameof(CanPauseOrResume));
                RefreshCommandStates();
            }
        }
    }
    public string AutoPlayButtonText => IsAutoPlaying ? "Pause" : "Resume";
    public bool CanPauseOrResume => _simulator.IsInitialized && !_simulator.IsCompleted;

    private bool _isCalculationsModalOpen;
    public bool IsCalculationsModalOpen
    {
        get => _isCalculationsModalOpen;
        set => SetProperty(ref _isCalculationsModalOpen, value);
    }

    private bool _hasResult;
    public bool HasResult
    {
        get => _hasResult;
        private set
        {
            if (SetProperty(ref _hasResult, value))
            {
                OnPropertyChanged(nameof(ShowWelcomeCard));
                OnPropertyChanged(nameof(CanPauseOrResume));
                RefreshCommandStates();
            }
        }
    }
    public bool ShowWelcomeCard => !HasResult;

    private string _selectedSubTab = "Simulator";
    public string SelectedSubTab
    {
        get => _selectedSubTab;
        set => SetProperty(ref _selectedSubTab, value);
    }

    private string? _reportExportStatus;
    public string? ReportExportStatus
    {
        get => _reportExportStatus;
        private set
        {
            if (SetProperty(ref _reportExportStatus, value))
                OnPropertyChanged(nameof(HasReportExportStatus));
        }
    }
    public bool HasReportExportStatus => !string.IsNullOrEmpty(ReportExportStatus);

    private string _selectedStatusFilter = "All Statuses";
    public string SelectedStatusFilter
    {
        get => _selectedStatusFilter;
        set
        {
            if (SetProperty(ref _selectedStatusFilter, value))
                ApplyCustomerFilter();
        }
    }

    private string? _errorMessage;
    public string? ErrorMessage { get => _errorMessage; private set => SetProperty(ref _errorMessage, value); }
    public bool HasError => !string.IsNullOrEmpty(ErrorMessage);

    private string? _dataImportSummary;
    public string? DataImportSummary { get => _dataImportSummary; private set => SetProperty(ref _dataImportSummary, value); }
    public bool HasDataImportSummary => !string.IsNullOrEmpty(DataImportSummary);

    private DiscreteSimulationSnapshot? _snapshot;
    public DiscreteSimulationSnapshot? Snapshot
    {
        get => _snapshot;
        private set => SetProperty(ref _snapshot, value);
    }

    private QueueMetrics _simulatedMetrics = new();
    public QueueMetrics SimulatedMetrics { get => _simulatedMetrics; private set => SetProperty(ref _simulatedMetrics, value); }

    private QueueMetrics _analyticalReference = new();
    public QueueMetrics AnalyticalReference { get => _analyticalReference; private set => SetProperty(ref _analyticalReference, value); }

    private string _headerTitle = "J. Clothing Checkout Simulator";
    public string HeaderTitle { get => _headerTitle; private set => SetProperty(ref _headerTitle, value); }

    private string _headerSubtitle = "Configure parameters on the left and click Run Simulation to animate step by step.";
    public string HeaderSubtitle { get => _headerSubtitle; private set => SetProperty(ref _headerSubtitle, value); }

    public string TimeUnitLabel => SettingsService.Instance.TimeUnitLabel;

    // --- Collections for Tables & Live Queue ---
    public ObservableCollection<SimCustomerRecord> FilteredCustomers { get; } = [];
    public ObservableCollection<SimCustomerRecord> WaitingQueueItems { get; } = [];
    public bool IsWaitingQueueEmpty => WaitingQueueItems.Count == 0;
    public ObservableCollection<ServerSummary> ServerSummaries { get; } = [];
    public ObservableCollection<PrioritySummary> PrioritySummaries { get; } = [];
    public ObservableCollection<string> EventLogItems { get; } = [];
    public ObservableCollection<ReportMetricRow> ComparisonRows { get; } = [];
    public ObservableCollection<int> PriorityChoices { get; } = new() { 1, 2, 3 };

    // --- Interactive Waiting Queue Controls ---
    private int _manualPriority = 1;
    public int ManualPriority
    {
        get => _manualPriority;
        set => SetProperty(ref _manualPriority, Math.Clamp(value, 1, PriorityClassCount));
    }

    private string _manualServiceTimeText = "5.0";
    public string ManualServiceTimeText { get => _manualServiceTimeText; set => SetProperty(ref _manualServiceTimeText, value); }

    private SimCustomerRecord? _selectedQueuedCustomer;
    public SimCustomerRecord? SelectedQueuedCustomer
    {
        get => _selectedQueuedCustomer;
        set => SetProperty(ref _selectedQueuedCustomer, value);
    }

    // --- Gantt Chart Properties ---
    private IReadOnlyList<GanttSegment> _ganttSegments = Array.Empty<GanttSegment>();
    public IReadOnlyList<GanttSegment> GanttSegments { get => _ganttSegments; private set => SetProperty(ref _ganttSegments, value); }

    private int _ganttServerCount = 1;
    public int GanttServerCount { get => _ganttServerCount; private set => SetProperty(ref _ganttServerCount, value); }

    private double _ganttTotalTime = 10.0;
    public double GanttTotalTime { get => _ganttTotalTime; private set => SetProperty(ref _ganttTotalTime, value); }

    private double _ganttZoomFactor = 1.0;
    public double GanttZoomFactor
    {
        get => _ganttZoomFactor;
        set
        {
            double clamped = Math.Clamp(value, 0.5, 6.0);
            if (SetProperty(ref _ganttZoomFactor, clamped))
                OnPropertyChanged(nameof(GanttZoomPercentText));
        }
    }
    public string GanttZoomPercentText => $"{GanttZoomFactor * 100:0}%";

    private GanttSegment? _selectedGanttSegment;
    public GanttSegment? SelectedGanttSegment
    {
        get => _selectedGanttSegment;
        set
        {
            if (SetProperty(ref _selectedGanttSegment, value))
                OnPropertyChanged(nameof(HasSelectedGanttSegment));
        }
    }
    public bool HasSelectedGanttSegment => SelectedGanttSegment != null;

    // --- OxyPlot Models ---
    public PlotModel WaitingTimePlot { get; } = new();
    public PlotModel TurnaroundPlot { get; } = new();
    public PlotModel QueueLengthPlot { get; } = new();
    public PlotModel ArrivalServicePlot { get; } = new();
    public PlotModel TabulatedComparisonPlot { get; } = new();

    // --- Commands ---
    public RelayCommand RunCommand { get; }
    public RelayCommand ToggleAutoPlayCommand { get; }
    public RelayCommand ResetCommand { get; }
    public RelayCommand OpenCalculationsModalCommand { get; }
    public RelayCommand CloseCalculationsModalCommand { get; }
    public RelayCommand LoadJClothingPresetCommand { get; }
    public RelayCommand ExportCsvCommand { get; }
    public RelayCommand DownloadPdfReportCommand { get; }
    public RelayCommand AddManualCustomerCommand { get; }
    public RelayCommand RemoveManualCustomerCommand { get; }
    public RelayCommand ZoomInGanttCommand { get; }
    public RelayCommand ZoomOutGanttCommand { get; }
    public RelayCommand ResetZoomGanttCommand { get; }

    public SimulationViewModel()
    {
        _autoPlayTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(360) };
        _autoPlayTimer.Tick += (_, _) => OnAutoPlayTick();

        RunCommand = new RelayCommand(StartAutoPlaySimulation, () => !IsRunning);
        ToggleAutoPlayCommand = new RelayCommand(ToggleAutoPlay, () => _simulator.IsInitialized && !_simulator.IsCompleted);
        ResetCommand = new RelayCommand(ResetSimulation, () => HasResult || _simulator.IsInitialized);
        OpenCalculationsModalCommand = new RelayCommand(() => IsCalculationsModalOpen = true, () => HasResult && Snapshot != null);
        CloseCalculationsModalCommand = new RelayCommand(() => IsCalculationsModalOpen = false);

        LoadJClothingPresetCommand = new RelayCommand(LoadJClothingPreset);
        ExportCsvCommand = new RelayCommand(ExportCsv, () => Snapshot?.Customers.Count > 0);
        DownloadPdfReportCommand = new RelayCommand(DownloadPdfReport, () => HasResult && Snapshot != null);
        AddManualCustomerCommand = new RelayCommand(AddManualCustomer, () => _simulator.IsInitialized && !_simulator.IsCompleted);
        RemoveManualCustomerCommand = new RelayCommand(RemoveManualCustomer, () => _simulator.IsInitialized && !_simulator.IsCompleted && WaitingQueueItems.Count > 0);

        ZoomInGanttCommand = new RelayCommand(() => GanttZoomFactor += 0.25);
        ZoomOutGanttCommand = new RelayCommand(() => GanttZoomFactor -= 0.25);
        ResetZoomGanttCommand = new RelayCommand(() => GanttZoomFactor = 1.0);

        BuildAllPlots();

        SettingsService.Instance.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SettingsService.TimeUnitLabel))
                OnPropertyChanged(nameof(TimeUnitLabel));
        };
    }

    private void RebuildPriorityChoices()
    {
        PriorityChoices.Clear();
        for (int i = 1; i <= PriorityClassCount; i++)
            PriorityChoices.Add(i);
        if (ManualPriority > PriorityClassCount) ManualPriority = PriorityClassCount;
    }

    private void RefreshCommandStates()
    {
        RelayCommand.RaiseCanExecuteChanged();
        OnPropertyChanged(nameof(CanPauseOrResume));
    }

    public void LoadJClothingPreset()
    {
        StopAutoPlay();
        ServerCount = 1;
        SelectedDiscipline = "FIFO (No Priority)";
        ArrivalDistribution = DistributionType.Poisson;
        ServiceDistribution = DistributionType.Exponential;
        UseMeanTimes = true;
        MeanInterarrivalTime = 15.9563;
        MeanServiceTime = 11.9140;
        ArrivalTimeVariance = 255.9709;
        ServiceTimeVariance = 143.5978;
        StopTime = 420.0;
        FirstArrivalAtZero = true;
        DataImportSummary = "Loaded J. LuckyOne M/M/1 Preset (c=1 FIFO, Poisson CDF lookup λ=15.96 min, Exp service 1/μ=11.91 min).";
        OnPropertyChanged(nameof(HasDataImportSummary));
        StartAutoPlaySimulation();
    }

    private SimulationConfig? BuildValidatedConfig()
    {
        if (IsArrivalUniform && ArrivalMax < ArrivalMin)
        {
            ErrorMessage = "Arrival Uniform Max (b) must be >= Min (a).";
            OnPropertyChanged(nameof(HasError));
            return null;
        }
        if (IsServiceUniform && ServiceMax < ServiceMin)
        {
            ErrorMessage = "Service Uniform Max (b) must be >= Min (a).";
            OnPropertyChanged(nameof(HasError));
            return null;
        }

        double arrRate = IsArrivalUniform
            ? 1.0 / Math.Max(1e-6, (ArrivalMin + ArrivalMax) / 2.0)
            : ArrivalRate;

        double srvRate = IsServiceUniform
            ? 1.0 / Math.Max(1e-6, (ServiceMin + ServiceMax) / 2.0)
            : ServiceRate;

        double arrVar = ArrivalDistribution switch
        {
            DistributionType.Uniform => Math.Pow(ArrivalMax - ArrivalMin, 2) / 12.0,
            DistributionType.Deterministic => 0.0,
            DistributionType.Exponential => Math.Pow(1.0 / Math.Max(1e-9, arrRate), 2),
            DistributionType.Poisson => 1.0 / Math.Max(1e-9, arrRate),
            _ => ArrivalTimeVariance
        };

        double srvVar = ServiceDistribution switch
        {
            DistributionType.Uniform => Math.Pow(ServiceMax - ServiceMin, 2) / 12.0,
            DistributionType.Deterministic => 0.0,
            DistributionType.Exponential => Math.Pow(1.0 / Math.Max(1e-9, srvRate), 2),
            _ => ServiceTimeVariance
        };

        var input = new QueueInput
        {
            ArrivalRate = arrRate,
            ServiceRate = srvRate,
            ServerCount = ServerCount,
            ArrivalTimeVariance = arrVar,
            ServiceTimeVariance = srvVar,
            ArrivalDistribution = ArrivalDistribution,
            ServiceDistribution = ServiceDistribution
        };

        var err = input.Validate(requireStability: false);
        if (err != null)
        {
            ErrorMessage = err;
            OnPropertyChanged(nameof(HasError));
            return null;
        }

        if (!IsArrivalPoisson && StopTime <= 0)
        {
            ErrorMessage = "Simulation Stop Time (Clock) must be greater than 0.";
            OnPropertyChanged(nameof(HasError));
            return null;
        }

        ErrorMessage = null;
        OnPropertyChanged(nameof(HasError));

        return new SimulationConfig
        {
            Input = input,
            StopTime = IsArrivalPoisson ? null : StopTime,
            UsePoissonCdfStop = IsArrivalPoisson,
            WarmUpCount = 0,
            Discipline = DisciplineEnum,
            PriorityClassCount = PriorityClassCount,
            FirstArrivalAtZero = FirstArrivalAtZero,
            ArrivalMin = IsArrivalUniform ? ArrivalMin : null,
            ArrivalMax = IsArrivalUniform ? ArrivalMax : null,
            ServiceMin = IsServiceUniform ? ServiceMin : null,
            ServiceMax = IsServiceUniform ? ServiceMax : null,
            Seed = null
        };
    }

    private void StartAutoPlaySimulation()
    {
        StopAutoPlay();
        var config = BuildValidatedConfig();
        if (config == null) return;

        try
        {
            _simulator.Initialize(config);
            SelectedSubTab = "Simulator";
            _simulator.StepNextEvent();
            var snap = _simulator.BuildSnapshot(isStepMode: !_simulator.IsCompleted);
            ApplySnapshot(snap, config.Input);

            if (!snap.IsCompleted)
            {
                IsAutoPlaying = true;
                _autoPlayTimer.Start();
            }
        }
        catch (Exception ex)
        {
            ErrorMessage = $"Simulation failed: {ex.Message}";
            OnPropertyChanged(nameof(HasError));
        }
    }

    private void StepOnce()
    {
        if (!_simulator.IsInitialized) return;
        _simulator.StepNextEvent();
        var config = BuildValidatedConfig();
        var snap = _simulator.BuildSnapshot(isStepMode: !_simulator.IsCompleted);
        ApplySnapshot(snap, config?.Input ?? new QueueInput());
        if (snap.IsCompleted)
        {
            StopAutoPlay();
        }
    }

    private void ToggleAutoPlay()
    {
        if (IsAutoPlaying)
            StopAutoPlay();
        else if (_simulator.IsInitialized && !_simulator.IsCompleted)
        {
            IsAutoPlaying = true;
            _autoPlayTimer.Start();
        }
    }

    private void StopAutoPlay()
    {
        _autoPlayTimer.Stop();
        IsAutoPlaying = false;
    }

    private void OnAutoPlayTick()
    {
        if (!_simulator.IsInitialized || _simulator.IsCompleted)
        {
            StopAutoPlay();
            return;
        }
        StepOnce();
    }

    private void ResetSimulation()
    {
        StopAutoPlay();
        IsCalculationsModalOpen = false;
        HasResult = false;
        Snapshot = null;
        OnPropertyChanged(nameof(ShowPriorityColumn));
        OnPropertyChanged(nameof(ShowServerColumn));
        FilteredCustomers.Clear();
        WaitingQueueItems.Clear();
        ServerSummaries.Clear();
        PrioritySummaries.Clear();
        EventLogItems.Clear();
        ComparisonRows.Clear();
        OnPropertyChanged(nameof(IsWaitingQueueEmpty));
        GanttSegments = Array.Empty<GanttSegment>();
        SelectedGanttSegment = null;
        HeaderTitle = "J. Clothing Checkout Simulator";
        HeaderSubtitle = "Configure parameters on the left and click Run Simulation to animate step by step.";
        RefreshCommandStates();
    }

    private void AddManualCustomer()
    {
        if (!_simulator.IsInitialized) return;
        double? customService = null;
        if (!string.IsNullOrWhiteSpace(ManualServiceTimeText) &&
            double.TryParse(ManualServiceTimeText.Trim(), out double parsed) && parsed > 0)
        {
            customService = parsed;
        }

        _simulator.AddManualCustomer(ManualPriority, customService);
        var config = BuildValidatedConfig();
        var snap = _simulator.BuildSnapshot(isStepMode: !_simulator.IsCompleted);
        ApplySnapshot(snap, config?.Input ?? new QueueInput());
    }

    private void RemoveManualCustomer()
    {
        if (!_simulator.IsInitialized) return;
        int? targetId = SelectedQueuedCustomer?.Id;
        _simulator.RemoveCustomerFromQueue(targetId);
        SelectedQueuedCustomer = null;
        var config = BuildValidatedConfig();
        var snap = _simulator.BuildSnapshot(isStepMode: !_simulator.IsCompleted);
        ApplySnapshot(snap, config?.Input ?? new QueueInput());
    }

    private void ApplySnapshot(DiscreteSimulationSnapshot snap, QueueInput input)
    {
        Snapshot = snap;
        OnPropertyChanged(nameof(ShowPriorityColumn));
        OnPropertyChanged(nameof(ShowServerColumn));
        SimulatedMetrics = snap.Metrics;

        // Compute Analytical reference (if ρ < 1)
        if (input.Validate(requireStability: true) == null)
        {
            AnalyticalReference = AnalyticalCalculatorFactory.CalculateFromInput(input);
        }
        else
        {
            AnalyticalReference = new QueueMetrics
            {
                ModelName = AnalyticalCalculatorFactory.InferModelType(input),
                ServerCount = input.ServerCount,
                Rho = input.Rho,
                IdleProportion = input.IdleProportion
            };
        }

        HeaderTitle = snap.ModelTitle;
        HeaderSubtitle = $"Clock: {snap.Clock:F3} {TimeUnitLabel}  •  Events Processed: {snap.EventsProcessed}  •  " +
                         $"Served: {snap.TotalServed}/{snap.TotalGenerated}  •  Status: {snap.StatusText}";

        ApplyCustomerFilter();

        WaitingQueueItems.Clear();
        foreach (var q in snap.WaitingQueue) WaitingQueueItems.Add(q);
        OnPropertyChanged(nameof(IsWaitingQueueEmpty));

        ServerSummaries.Clear();
        foreach (var s in snap.ServerSummaries) ServerSummaries.Add(s);

        PrioritySummaries.Clear();
        foreach (var p in snap.PrioritySummaries) PrioritySummaries.Add(p);

        EventLogItems.Clear();
        foreach (var log in snap.EventLog.Reverse()) EventLogItems.Add(log);

        GanttServerCount = snap.Metrics.ServerCount;
        GanttTotalTime = Math.Max(snap.Clock, snap.GanttSegments.Count > 0 ? snap.GanttSegments.Max(g => g.EndTime) : 0.0);
        GanttSegments = snap.GanttSegments;

        UpdatePlots(snap);
        UpdateComparisonTable(snap);

        HasResult = true;
        RefreshCommandStates();
    }

    private void ApplyCustomerFilter()
    {
        FilteredCustomers.Clear();
        if (Snapshot == null) return;

        IEnumerable<SimCustomerRecord> query = Snapshot.Customers;
        if (SelectedStatusFilter != "All Statuses" &&
            Enum.TryParse<CustomerStatus>(SelectedStatusFilter, out var statusFilter))
        {
            query = query.Where(c => c.Status == statusFilter);
        }

        foreach (var c in query)
            FilteredCustomers.Add(c);
    }

    private void ExportCsv()
    {
        if (Snapshot == null || Snapshot.Customers.Count == 0) return;

        var dialog = new SaveFileDialog
        {
            Filter = "CSV File (*.csv)|*.csv",
            FileName = $"JClothing_Simulation_{DateTime.Now:yyyyMMdd_HHmm}.csv"
        };
        if (dialog.ShowDialog() != true) return;

        var sb = new StringBuilder();
        sb.AppendLine("ID,InterArrival,Arrival,Service,Priority,Server,Start,End,Wait,Response,Turnaround,Status");
        foreach (var c in Snapshot.Customers)
        {
            sb.AppendLine(string.Join(",",
                c.Label,
                c.InterarrivalTime.ToString("F4"),
                c.ArrivalTime.ToString("F4"),
                c.ServiceTime.ToString("F4"),
                c.PriorityLabel,
                c.ServerLabel,
                c.ServiceStartTime?.ToString("F4") ?? "-",
                c.DepartureTime?.ToString("F4") ?? "-",
                c.WaitTime.ToString("F4"),
                c.ResponseTime.ToString("F4"),
                c.TurnaroundTime.ToString("F4"),
                c.Status));
        }

        File.WriteAllText(dialog.FileName, sb.ToString());
    }

    private void DownloadPdfReport()
    {
        if (Snapshot == null) return;
        var config = BuildValidatedConfig();
        if (config == null) return;

        try
        {
            var defaultFolder = SettingsService.Instance.DefaultExportFolder;
            var dialog = new SaveFileDialog
            {
                Filter = "PDF Report (*.pdf)|*.pdf",
                FileName = $"JClothing_Simulation_Report_{DateTime.Now:yyyyMMdd_HHmm}.pdf",
                InitialDirectory = !string.IsNullOrEmpty(defaultFolder) && Directory.Exists(defaultFolder) ? defaultFolder : string.Empty
            };
            if (dialog.ShowDialog() != true) return;

            byte[]? chartBytes = null;
            try
            {
                chartBytes = ExportPlotForPrint(TabulatedComparisonPlot);
            }
            catch
            {
                // Best-effort chart embedding
            }

            var notesSb = new StringBuilder();
            notesSb.AppendLine($"Model: {Snapshot.ModelTitle} | Clock: {Snapshot.Clock:F3} {TimeUnitLabel} | Served: {Snapshot.TotalServed}/{Snapshot.TotalGenerated}");
            foreach (var srv in Snapshot.ServerSummaries)
                notesSb.AppendLine($"{srv.ServerName}: Busy={srv.BusyTime:F3}, Idle={srv.IdleTime:F3}, Utilization={srv.Utilization:P1}, Served={srv.CustomersServed}");

            if (Snapshot.PrioritySummaries.Count > 0)
            {
                notesSb.AppendLine("Priority-Wise Summary:");
                foreach (var p in Snapshot.PrioritySummaries)
                    notesSb.AppendLine($"  {p.PriorityLabel}: Count={p.Count}, Avg TA={p.AvgTurnaround:F3}, Avg WT={p.AvgWait:F3}, Avg Resp={p.AvgResponse:F3}");
            }

            var simResult = new SimulationResult
            {
                Metrics = Snapshot.Metrics,
                CustomersSimulated = Snapshot.TotalServed,
                WarmUpCustomersDiscarded = config.WarmUpCount
            };

            var analyticalResults = !string.IsNullOrEmpty(AnalyticalReference.ModelName) && AnalyticalReference.Rho < 1.0
                ? new List<QueueMetrics> { AnalyticalReference }
                : new List<QueueMetrics> { Snapshot.Metrics };

            var data = new ReportData
            {
                Title = $"{Snapshot.ModelTitle} — J. Clothing Report",
                Input = config.Input,
                Results = analyticalResults,
                Simulation = simResult,
                ChartImage = chartBytes,
                ChartCaption = "Simulated vs. Tabulated (Analytical) comparison chart.",
                AdditionalNotes = notesSb.ToString().TrimEnd()
            };

            ReportGenerator.GenerateToFile(data, dialog.FileName);
            ReportExportStatus = $"PDF report saved to {dialog.FileName}";
        }
        catch (Exception ex)
        {
            ReportExportStatus = $"Failed to export PDF: {ex.Message}";
        }
    }

    private static byte[] ExportPlotForPrint(PlotModel model)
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

    private void BuildAllPlots()
    {
        ConfigureLinePlot(WaitingTimePlot, "Waiting Time vs. Customer Number", "Customer #", "Wait Time", Theming.ChartTheme.Accent, "Waiting Time");
        ConfigureTurnaroundPlot();
        ConfigureQueueLengthPlot();
        ConfigureArrivalServicePlot();
        ConfigureTabulatedComparisonPlot();
    }

    private static void ConfigureLinePlot(PlotModel model, string title, string xTitle, string yTitle, OxyColor color, string seriesTitle)
    {
        model.Title = title;
        Theming.ChartTheme.Apply(model);
        model.Axes.Add(new LinearAxis { Position = AxisPosition.Bottom, Title = xTitle, MajorGridlineStyle = LineStyle.Solid, MajorGridlineColor = Theming.ChartTheme.GridlineColor });
        model.Axes.Add(new LinearAxis { Position = AxisPosition.Left, Title = yTitle, Minimum = 0, MajorGridlineStyle = LineStyle.Solid, MajorGridlineColor = Theming.ChartTheme.GridlineColor });
        model.Series.Add(new LineSeries { Title = seriesTitle, Color = color, StrokeThickness = 2, MarkerType = MarkerType.Circle, MarkerSize = 2.5 });
    }

    private void ConfigureTurnaroundPlot()
    {
        TurnaroundPlot.Title = "Turnaround & Response Time vs. Customer Number";
        Theming.ChartTheme.Apply(TurnaroundPlot);
        TurnaroundPlot.Axes.Add(new LinearAxis { Position = AxisPosition.Bottom, Title = "Customer #", MajorGridlineStyle = LineStyle.Solid, MajorGridlineColor = Theming.ChartTheme.GridlineColor });
        TurnaroundPlot.Axes.Add(new LinearAxis { Position = AxisPosition.Left, Title = "Time", Minimum = 0, MajorGridlineStyle = LineStyle.Solid, MajorGridlineColor = Theming.ChartTheme.GridlineColor });
        TurnaroundPlot.Series.Add(new LineSeries { Title = "Turnaround (TAT)", Color = OxyColor.FromRgb(0x0E, 0xA5, 0xE9), StrokeThickness = 2 });
        TurnaroundPlot.Series.Add(new LineSeries { Title = "Response Time", Color = Theming.ChartTheme.Warning, StrokeThickness = 2, LineStyle = LineStyle.Dash });
    }

    private void ConfigureQueueLengthPlot()
    {
        QueueLengthPlot.Title = "Queue Length Q(t) Over Simulation Clock";
        Theming.ChartTheme.Apply(QueueLengthPlot);
        QueueLengthPlot.Axes.Add(new LinearAxis { Position = AxisPosition.Bottom, Title = "Simulation Clock Time", Minimum = 0, MajorGridlineStyle = LineStyle.Solid, MajorGridlineColor = Theming.ChartTheme.GridlineColor });
        QueueLengthPlot.Axes.Add(new LinearAxis { Position = AxisPosition.Left, Title = "Customers Waiting Q(t)", Minimum = 0, MajorGridlineStyle = LineStyle.Solid, MajorGridlineColor = Theming.ChartTheme.GridlineColor });
        QueueLengthPlot.Series.Add(new StairStepSeries { Title = "Q(t)", Color = Theming.ChartTheme.Success, StrokeThickness = 2 });
    }

    private void ConfigureArrivalServicePlot()
    {
        ArrivalServicePlot.Title = "Inter-Arrival & Service Time vs. Customer Number";
        Theming.ChartTheme.Apply(ArrivalServicePlot);
        ArrivalServicePlot.Axes.Add(new LinearAxis { Position = AxisPosition.Bottom, Title = "Customer #", MajorGridlineStyle = LineStyle.Solid, MajorGridlineColor = Theming.ChartTheme.GridlineColor });
        ArrivalServicePlot.Axes.Add(new LinearAxis { Position = AxisPosition.Left, Title = "Duration", Minimum = 0, MajorGridlineStyle = LineStyle.Solid, MajorGridlineColor = Theming.ChartTheme.GridlineColor });
        ArrivalServicePlot.Series.Add(new LineSeries { Title = "Inter-arrival", Color = Theming.ChartTheme.Accent, StrokeThickness = 1.8 });
        ArrivalServicePlot.Series.Add(new LineSeries { Title = "Service Time", Color = Theming.ChartTheme.Danger, StrokeThickness = 1.8 });
    }

    private void ConfigureTabulatedComparisonPlot()
    {
        TabulatedComparisonPlot.Title = "Simulated vs. Tabulated (Analytical) Metrics";
        Theming.ChartTheme.Apply(TabulatedComparisonPlot);
        TabulatedComparisonPlot.Axes.Add(new CategoryAxis
        {
            Position = AxisPosition.Left,
            Title = "Metric",
            Labels = { "Utilization", "Idle %", "L", "Lq", "W (TAT)", "Wq", "Resp. Time" }
        });
        TabulatedComparisonPlot.Axes.Add(new LinearAxis
        {
            Position = AxisPosition.Bottom,
            Title = "Value",
            Minimum = 0,
            MajorGridlineStyle = LineStyle.Solid,
            MajorGridlineColor = Theming.ChartTheme.GridlineColor
        });
        TabulatedComparisonPlot.Series.Add(new BarSeries { Title = "Tabulated (Analytical)", FillColor = Theming.ChartTheme.Accent });
        TabulatedComparisonPlot.Series.Add(new BarSeries { Title = "Simulated", FillColor = Theming.ChartTheme.Success });
    }

    private void UpdatePlots(DiscreteSimulationSnapshot snap)
    {
        var waitSeries = (LineSeries)WaitingTimePlot.Series[0];
        var tatSeries = (LineSeries)TurnaroundPlot.Series[0];
        var respSeries = (LineSeries)TurnaroundPlot.Series[1];
        var qSeries = (StairStepSeries)QueueLengthPlot.Series[0];
        var iaSeries = (LineSeries)ArrivalServicePlot.Series[0];
        var srvSeries = (LineSeries)ArrivalServicePlot.Series[1];

        waitSeries.Points.Clear();
        tatSeries.Points.Clear();
        respSeries.Points.Clear();
        qSeries.Points.Clear();
        iaSeries.Points.Clear();
        srvSeries.Points.Clear();

        var customers = snap.Customers;
        int step = Math.Max(1, customers.Count / 500);
        for (int i = 0; i < customers.Count; i += step)
        {
            var c = customers[i];
            if (c.Status == CustomerStatus.Served)
            {
                waitSeries.Points.Add(new DataPoint(c.Id, c.WaitTime));
                tatSeries.Points.Add(new DataPoint(c.Id, c.TurnaroundTime));
                respSeries.Points.Add(new DataPoint(c.Id, c.ResponseTime));
            }
            iaSeries.Points.Add(new DataPoint(c.Id, c.InterarrivalTime));
            srvSeries.Points.Add(new DataPoint(c.Id, c.ServiceTime));
        }

        foreach (var pt in snap.QueueHistory)
            qSeries.Points.Add(new DataPoint(pt.Time, pt.QueueLength));

        WaitingTimePlot.InvalidatePlot(true);
        TurnaroundPlot.InvalidatePlot(true);
        QueueLengthPlot.InvalidatePlot(true);
        ArrivalServicePlot.InvalidatePlot(true);
    }

    private void UpdateComparisonTable(DiscreteSimulationSnapshot snap)
    {
        ComparisonRows.Clear();
        var analyticalBar = (BarSeries)TabulatedComparisonPlot.Series[0];
        var simulatedBar = (BarSeries)TabulatedComparisonPlot.Series[1];
        analyticalBar.Items.Clear();
        simulatedBar.Items.Clear();

        var analytical = AnalyticalReference;
        var sim = snap.Metrics;
        bool validAnalytical = !string.IsNullOrEmpty(analytical.ModelName) && analytical.Rho < 1.0 && !double.IsInfinity(analytical.L);

        void AddRow(string name, string unit, double anaVal, double simVal, string fmt)
        {
            string anaText = validAnalytical ? anaVal.ToString(fmt) : "Unstable (ρ≥1)";
            string diffText = "—";
            if (validAnalytical)
            {
                double diff = simVal - anaVal;
                double rel = anaVal == 0 ? 0 : diff / anaVal;
                diffText = $"{diff:+0.0000;-0.0000;0.0000} ({rel:+0.0%;-0.0%;0.0%})";
            }
            ComparisonRows.Add(new ReportMetricRow(name, unit, anaText, simVal.ToString(fmt), diffText));
            analyticalBar.Items.Add(new BarItem(validAnalytical ? anaVal : 0.0));
            simulatedBar.Items.Add(new BarItem(simVal));
        }

        AddRow("Utilization (ρ)", "Share of server capacity", analytical.Rho, sim.Rho, "P2");
        AddRow("Idle Time (1 - ρ)", "Share of idle capacity", analytical.IdleProportion, sim.IdleProportion, "P2");
        AddRow("Avg in System (L)", "Customers", analytical.L, sim.L, "N4");
        AddRow("Avg in Queue (Lq)", "Customers", analytical.Lq, sim.Lq, "N4");
        AddRow("Turnaround / Time in System (W)", TimeUnitLabel, analytical.W, sim.W, "N4");
        AddRow("Queue Wait (Wq)", TimeUnitLabel, analytical.Wq, sim.Wq, "N4");
        AddRow("Avg Response Time", TimeUnitLabel, analytical.AvgResponseTime, sim.AvgResponseTime, "N4");

        TabulatedComparisonPlot.InvalidatePlot(true);
    }

    public static void SavePlotPng(PlotModel model, string defaultName)
    {
        var dialog = new SaveFileDialog
        {
            Filter = "PNG Image (*.png)|*.png",
            FileName = $"{defaultName}_{DateTime.Now:yyyyMMdd_HHmm}.png"
        };
        if (dialog.ShowDialog() != true) return;

        using var stream = File.Create(dialog.FileName);
        var exporter = new PngExporter { Width = 960, Height = 520 };
        exporter.Export(model, stream);
    }
}
