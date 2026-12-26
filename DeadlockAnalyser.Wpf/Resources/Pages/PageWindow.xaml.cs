using DeadlockAnalyser.ViewModels.Shared;
using System.Data.Common;
using System.Windows.Controls;
using System.Windows;
using DeadlockAnalyser.Core.Interfaces;
using DeadlockAnalyser.Core.Models;
using DeadlockAnalyser.Core.Resources.Pages;
using DeadlockAnalyser.Core.Resources;

namespace DeadlockAnalyser.Resources.Pages;

public partial class PageWindow : Window
{
    private readonly AsyncOperation lookup = new();

    private void GenerateColumn(object sender, DataGridAutoGeneratingColumnEventArgs e)
    {
        if (e.PropertyName == "Slot") e.Cancel = true;
        else if (e.PropertyName == "Slot (column)") e.Column.Header = "Slot";
    }

    internal PageWindow(IPageReader reader, string server, ResourceLocator target, DatabaseMapping? mapping = null)
    {
        InitializeComponent();
        Title = $"Page {target.FileId}:{target.PageId}";
        if (mapping != null) Title += $" · Restored {mapping.Target}";
        Heading.Text = $"{Title} · {target.Database} · {server}";
        Details.Text = target.Resource.ObjectName;
        Status.Text = "Checking page ownership and reading DBCC PAGE…";
        Closed += (_, _) => lookup.Discard();
        Loaded += async (_, _) =>
        {
            using var operation = lookup.Start();
            try
            {
                var (info, fields) = await reader.ReadAsync(server, mapping?.Resolve(target, server) ?? target, operation.Token);
                if (!operation.CanPublish) return;
                var records = PageField.Records(fields);
                Details.Text = info;
                Records.ItemsSource = records.DefaultView;
                CountLabel.Text = $"Records ({records.Rows.Count})";
                Status.Text = records.Rows.Count == 0
                    ? "SQL Server returned no decoded record columns for this page."
                    : "Current page contents may differ from the deadlock. A page lock does not identify individual affected rows.";
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) when (ex is DbException or InvalidOperationException or ArgumentException or TimeoutException)
            {
                if (operation.CanPublish) Status.Text = $"Page unavailable. {ex.Message}";
            }
        };
    }
}
