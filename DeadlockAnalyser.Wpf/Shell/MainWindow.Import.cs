using System.Windows;
using DeadlockAnalyser.ViewModels.Shared;

namespace DeadlockAnalyser.Shell;

public partial class MainWindow
{
    private readonly AsyncOperation fileImport = new();

    private async void OpenFile(object sender, RoutedEventArgs e)
    {
        var paths = picker.ChooseDeadlocks(this);
        if (paths.Length > 0) await ImportFiles(paths);
    }

    private async void PasteXml(object sender, RoutedEventArgs e)
    {
        Status.ToolTip = null;
        string text;
        try { text = Clipboard.GetText(); }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            Status.Text = "Clipboard unavailable. Try again.";
            return;
        }
        if (string.IsNullOrWhiteSpace(text))
        {
            Status.Text = "Copy deadlock XML to the clipboard first.";
            return;
        }
        await Import("Reading clipboard XML...", token => model.ImportXmlAsync(text, token));
    }

    public Task ImportFiles(string[] paths) =>
        Import($"Reading {paths.Length} file(s)...", token => model.ImportFilesAsync(paths, token));

    private async Task Import(string message, Func<CancellationToken, Task> read)
    {
        using var operation = fileImport.Start();
        SetImporting(true);
        Status.Text = message;
        Status.ToolTip = null;
        try
        {
            await read(operation.Token);
            if (operation.CanPublish) DisplayBatch();
        }
        catch (OperationCanceledException) when (operation.Token.IsCancellationRequested) { }
        catch (Exception ex) when (ex is System.Xml.XmlException or System.IO.InvalidDataException or System.IO.IOException or UnauthorizedAccessException or ArgumentException)
        {
            if (operation.CanPublish) Status.Text = $"Import failed · {ex.Message}";
        }
        finally
        {
            if (operation.Finish()) SetImporting(false);
        }
    }

    private void SetImporting(bool active)
    {
        PasteButton.IsEnabled = OpenButton.IsEnabled = SqlButton.IsEnabled = !active;
        CancelImportButton.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
    }

    private void CancelImport(object sender, RoutedEventArgs e)
    {
        fileImport.Discard();
        SetImporting(false);
        Status.Text = "Import cancelled.";
        Status.ToolTip = model.Notes;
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
