using System.Windows;
using DeadlockAnalyser.Core.Interfaces;
using DeadlockAnalyser.Core.Models;
using DeadlockAnalyser.Core.Resources;
using DeadlockAnalyser.ViewModels.Restore;

namespace DeadlockAnalyser.DatabaseMappingUI;

public partial class RestoreWindow : Window
{
    private readonly RestoreDatabaseViewModel model;
    internal DatabaseMapping? Mapping => model.Mapping;

    internal RestoreWindow(IDatabaseCatalog catalog, IDatabaseMappingValidator validator,
        DeadlockGraph graph, string server, DatabaseMapping? current)
    {
        InitializeComponent();
        DataContext = model = new(catalog, validator, graph, server, current);
        Closed += (_, _) => model.Dispose();
    }

    private async void ListDatabases(object sender, RoutedEventArgs e) => await model.ListAsync();

    private async void Apply(object sender, RoutedEventArgs e)
    {
        if (await model.ApplyAsync() && IsLoaded) DialogResult = true;
    }
}
