using System.Windows;

namespace DeadlockAnalyser.Shell;

public partial class MainWindow
{
    private async void OpenFile(object sender, RoutedEventArgs e)
    {
        var paths = picker.ChooseDeadlocks(this);
        if (paths.Length > 0) await ImportFiles(paths);
    }

    public async Task ImportFiles(string[] paths)
    {
        OpenButton.IsEnabled = SqlButton.IsEnabled = false;
        Status.Text = $"Reading {paths.Length} file(s)…";
        try
        {
            await model.ImportFilesAsync(paths, CancellationToken.None);
            DisplayBatch();
        }
        finally { OpenButton.IsEnabled = SqlButton.IsEnabled = true; }
    }

    private void OpenEvents(object sender, RoutedEventArgs e)
    {
        if (dialogs.ImportEvents(this) is not { } import) return;
        model.Load(import.Result, import.Server, import.AutoResolve);
        DisplayBatch();
    }

    private void DisplayBatch()
    {
        Status.Text = model.Status;
        Status.ToolTip = model.Notes;
        Overview.BeginImport();
        Summary.SelectedIndex = -1;
        Summary.ItemsSource = model.Rows;
        Summary.SelectedIndex = model.Rows.Length == 0 ? -1 : 0;
        ComparisonPanel.ShowBatch(model.Groups);
        Views.SelectedItem = OverviewTab;
    }
}
