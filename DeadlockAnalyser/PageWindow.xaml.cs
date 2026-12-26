using System.Windows;
using System.Windows.Controls;
using DeadlockAnalyser.Core;
using Microsoft.Data.SqlClient;

namespace DeadlockAnalyser;

public partial class PageWindow : Window
{
    private readonly CancellationTokenSource closing = new();

    private void GenerateColumn(object sender, DataGridAutoGeneratingColumnEventArgs e)
    {
        if (e.PropertyName == "Slot") e.Cancel = true;
        else if (e.PropertyName == "Slot (column)") e.Column.Header = "Slot";
    }

    public PageWindow(string server, ResourceLocator target, DatabaseMapping? mapping = null)
    {
        InitializeComponent();
        Title = $"Page {target.FileId}:{target.PageId}";
        if (mapping != null) Title += $" · Restored {mapping.Target}";
        Heading.Text = $"{Title} · {target.Database} · {server}";
        Details.Text = target.Resource.ObjectName;
        Status.Text = "Checking page ownership and reading DBCC PAGE…";
        Closed += (_, _) => closing.Cancel();
        Loaded += async (_, _) =>
        {
            try
            {
                var (info, fields) = await PageReader.ReadAsync(server, mapping?.Resolve(target, server) ?? target, closing.Token);
                if (closing.IsCancellationRequested) return;
                var records = PageField.Records(fields);
                Details.Text = info;
                Records.ItemsSource = records.DefaultView;
                CountLabel.Text = $"Records ({records.Rows.Count})";
                Status.Text = records.Rows.Count == 0
                    ? "SQL Server returned no decoded record columns for this page."
                    : "Current page contents may differ from the deadlock. A page lock does not identify individual affected rows.";
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) when (ex is SqlException or InvalidOperationException or ArgumentException or TimeoutException)
            {
                Status.Text = $"Page unavailable. {ex.Message}";
            }
        };
    }
}
