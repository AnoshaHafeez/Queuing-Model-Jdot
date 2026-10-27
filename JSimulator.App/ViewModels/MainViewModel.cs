namespace JSimulator.App.ViewModels;

public class MainViewModel : ViewModelBase
{
    public CalculatorViewModel CalculatorVM { get; } = new();
    public SimulationViewModel SimulationVM { get; } = new();
    public ReportViewModel ReportVM { get; }

    public MainViewModel()
    {
        ReportVM = new ReportViewModel(SimulationVM);
    }

    private string _currentTab = "Calculator";
    public string CurrentTab
    {
        get => _currentTab;
        set
        {
            if (SetProperty(ref _currentTab, value))
                OnPropertyChanged(nameof(CurrentViewModel));
        }
    }

    public object CurrentViewModel => CurrentTab switch
    {
        "Calculator" => CalculatorVM,
        "Simulation" => SimulationVM,
        "Report" => ReportVM,
        _ => CalculatorVM
    };
}
