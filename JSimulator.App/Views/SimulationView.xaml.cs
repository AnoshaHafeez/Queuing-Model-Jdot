using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using JSimulator.App.ViewModels;

namespace JSimulator.App.Views;

public partial class SimulationView : UserControl
{
    public SimulationView()
    {
        InitializeComponent();
    }

    private void CalculationsBackdrop_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is SimulationViewModel vm)
            vm.IsCalculationsModalOpen = false;
    }

    private void SaveGanttPng_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Filter = "PNG Image (*.png)|*.png",
            FileName = $"JClothing_GanttChart_{DateTime.Now:yyyyMMdd_HHmm}.png"
        };
        if (dialog.ShowDialog() == true)
            GanttControl.SavePng(dialog.FileName);
    }

    private void SaveWaitPlot_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is SimulationViewModel vm)
            SimulationViewModel.SavePlotPng(vm.WaitingTimePlot, "WaitingTime");
    }

    private void SaveTurnaroundPlot_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is SimulationViewModel vm)
            SimulationViewModel.SavePlotPng(vm.TurnaroundPlot, "TurnaroundResponseTime");
    }

    private void SaveQueuePlot_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is SimulationViewModel vm)
            SimulationViewModel.SavePlotPng(vm.QueueLengthPlot, "QueueLength");
    }

    private void SaveArrivalPlot_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is SimulationViewModel vm)
            SimulationViewModel.SavePlotPng(vm.ArrivalServicePlot, "ArrivalServiceTime");
    }

    private void SaveComparisonPlot_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is SimulationViewModel vm)
            SimulationViewModel.SavePlotPng(vm.TabulatedComparisonPlot, "SimulatedVsTabulated");
    }

}
