using System.Windows;
using DeadlockAnalyser.Core.Comparison;
using DeadlockAnalyser.Core.Interfaces;
using DeadlockAnalyser.ViewModels.ExtendedEvents;

namespace DeadlockAnalyser.ExtendedEvents;

public partial class EventWindow : Window
{
    private readonly ExtendedEventsViewModel model;
    public string SelectedServer => model.SelectedServer;
    public bool AutoResolveResources => model.AutoResolve;
    public DeadlockImportResult? Result => model.Result;

    public EventWindow(IExtendedEventsReader reader)
    {
        InitializeComponent();
        DataContext = model = new(reader);
        Closed += (_, _) => model.Dispose();
    }

    private async void Import(object sender, RoutedEventArgs e)
    {
        if (await model.ImportAsync() && IsLoaded) DialogResult = true;
    }
}
