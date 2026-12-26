using DeadlockAnalyser.ViewModels.Sources;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows;
using DeadlockAnalyser.Core.Inspection;
using DeadlockAnalyser.Core.Interfaces;
using DeadlockAnalyser.Core.Overview;
using DeadlockAnalyser.Core.Resources;
using DeadlockAnalyser.Core.Sources;
using DeadlockAnalyser.Shared.Dialogs;
using DeadlockAnalyser.Shared.SqlRendering;
using DeadlockAnalyser.Shared;

namespace DeadlockAnalyser.Sources;

public partial class SqlSourceWindow : Window
{
    private readonly SqlSourceViewModel model;
    private readonly IFilePicker picker;
    private bool syncing;
    internal SqlSource Selection { get; private set; } = SqlSource.Captured;
    internal SqlDependency? Target => model.Target;

    internal SqlSourceWindow(ISqlDefinitionReader definitions, ISqlFileReader files, IFilePicker picker, LockRow row, string server, int index, SqlSource current,
        IReadOnlyDictionary<SqlDependency, (int Depth, SqlSource? Source)>? options = null, DatabaseMapping? mapping = null)
    {
        this.picker = picker;
        InitializeComponent();
        model = new(definitions, files, row, server, index, current, options, mapping);
        ContextLabel.Text = model.Context;
        Targets.ItemsSource = model.Targets;
        Targets.DisplayMemberPath = nameof(SqlSourceTarget.Label);
        Targets.Visibility = model.Targets.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        Targets.SelectedItem = model.Targets[0];
        Targets.SelectionChanged += (_, _) =>
        {
            if (Targets.SelectedItem is not SqlSourceTarget item) return;
            model.SelectTarget(item);
            ShowTarget();
        };
        foreach (var field in new[] { Server, Database, Schema, ObjectName })
            field.TextChanged += (_, _) =>
            {
                if (!syncing) _ = model.EditAsync(Server.Text, Database.Text, Schema.Text, ObjectName.Text);
            };
        Tabs.SelectionChanged += (_, e) =>
        {
            if (syncing || e.OriginalSource != Tabs) return;
            var tab = Tabs.SelectedItem == PasteTab ? SqlSourceType.Paste :
                Tabs.SelectedItem == FileTab ? SqlSourceType.File : SqlSourceType.SqlServer;
            _ = model.SwitchAsync(tab);
            ShowTab();
        };
        PasteBox.TextChanged += (_, _) => { if (!syncing) _ = model.PasteAsync(PasteBox.Text); };
        model.Changed += Render;
        Closed += (_, _) => model.Cancel();
        ShowTarget();
    }

    private void ShowTarget()
    {
        syncing = true;
        var a = model.Address;
        Server.Text = a.Server;
        Database.Text = a.Database;
        Schema.Text = a.Schema;
        ObjectName.Text = a.Name;
        PasteBox.Text = model.PasteText;
        ResetButton.Content = Target == null ? "Reset to captured SQL" : "Remove manual definition";
        Tabs.SelectedItem = model.Tab switch
        {
            SqlSourceType.File => FileTab,
            SqlSourceType.Paste => PasteTab,
            _ => ServerTab
        };
        syncing = false;
        ShowTab();
        _ = model.RefreshAsync();
    }

    private void ShowTab()
    {
        bool paste = model.Tab == SqlSourceType.Paste;
        PasteBox.Visibility = ToggleButton.Visibility = paste ? Visibility.Visible : Visibility.Collapsed;
        ToggleButton.Content = "Preview match";
        PreviewTitle.Text = paste ? "SQL editor" : "Source preview";
        if (paste) PasteBox.Focus();
    }

    private void Fetch(object sender, RoutedEventArgs e) => _ = model.FetchAsync();

    private void Browse(object sender, RoutedEventArgs e)
    {
        if (picker.ChooseSql(this) is { } path) LoadFile(path);
    }

    internal void LoadFile(string path) => _ = model.LoadFileAsync(path);

    private void Render()
    {
        var result = model.Validation;
        FileNameBox.Text = model.FileLabel;
        ApplyButton.IsEnabled = ToggleButton.IsEnabled = result.Selection != null;
        Preview.Children.Clear();
        Status.Text = result.Message;
        Status.ToolTip = result.Message;
        (MessageBoxArea.Background, Status.Foreground) = result.Preview?.Match switch
        {
            StatementMatch.Unverified => (Brushes.MistyRose, Brushes.Firebrick),
            StatementMatch.Partial => (LockColors.Requested, LockColors.RequestedText),
            null when result.Failed => (Brushes.MistyRose, Brushes.Firebrick),
            null => (Brushes.AliceBlue, Brushes.DarkSlateGray),
            _ => (LockColors.Held, LockColors.HeldText)
        };
        if (result.Preview is { } sql)
        {
            var editor = new RichTextBox { IsReadOnly = true, FontFamily = new FontFamily("Consolas"),
                BorderThickness = new Thickness(0), VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            var starts = SqlSourceRenderer.Render(sql, editor, new SqlHighlights(), [], preview: true);
            Preview.Children.Add(new SqlLineNumbers(editor, starts, sql));
            Preview.Children.Add(editor);
        }
    }

    private void ClearPaste(object sender, RoutedEventArgs e) => PasteBox.Clear();

    private void TogglePreview(object sender, RoutedEventArgs e)
    {
        bool preview = PasteBox.IsVisible;
        PasteBox.Visibility = preview ? Visibility.Collapsed : Visibility.Visible;
        ToggleButton.Content = preview ? "Edit SQL" : "Preview match";
        PreviewTitle.Text = preview ? "Source preview" : "SQL editor";
        if (!preview) PasteBox.Focus();
    }

    private void Apply(object sender, RoutedEventArgs e)
    {
        if (model.Validation.Selection is { } source)
        {
            Selection = source;
            DialogResult = true;
        }
    }

    private void Reset(object sender, RoutedEventArgs e) => DialogResult = true;
}
