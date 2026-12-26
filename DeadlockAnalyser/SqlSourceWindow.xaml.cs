using DeadlockAnalyser.Core;
using SqlException = Microsoft.Data.SqlClient.SqlException;
using Microsoft.Win32;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Frame = DeadlockAnalyser.Core.Frame;

namespace DeadlockAnalyser;

public partial class SqlSourceWindow : Window
{
    private readonly Frame frame;
    private readonly LockEntry[] locks;
    private readonly SqlSource?[] drafts = new SqlSource?[3];
    private CancellationTokenSource? operation;
    internal SqlSource Selection { get; private set; } = SqlSource.Captured;

    internal SqlDependency? Target { get; private set; }

    internal SqlSourceWindow(LockRow row, string server, int index, SqlSource current,
        IReadOnlyDictionary<SqlDependency, (int Depth, SqlSource? Source)>? options = null, DatabaseMapping? mapping = null)
    {
        InitializeComponent();
        frame = FrameSources.Frames(row.Worker)[index];
        locks = [.. row.Held, .. row.Requested];
        ContextLabel.Text = $"{row.Session}   /   Frame {index+1}   /   {FrameSources.Name(row.Worker, index)}";
        var address = ProcedureReader.Address(row.Worker, frame);
        Server.Text = server;
        Database.Text = mapping?.Matches(address.Database) == true ? mapping.Target : address.Database;
        Schema.Text = address.Schema;
        ObjectName.Text = ProcedureReader.Named(frame) ? address.Name : "";
        FileNameBox.Text = "Choose a .sql or .txt file";
        if (current.Kind == "From file")
        {
            drafts[1] = current;
            FileNameBox.Text = current.Detail;
            Tabs.SelectedIndex = 1;
        }
        if (current.Kind == "Pasted SQL")
        {
            PasteBox.Text = current.Definition ?? "";
            Tabs.SelectedIndex = 2;
        }
        foreach (var field in new[] { Server, Database, Schema, ObjectName })
            field.TextChanged += (_, _) => { drafts[0] = null; if (Tabs.SelectedIndex == 0) Refresh(); };
        Tabs.SelectionChanged += (_, e) => { if (e.OriginalSource == Tabs) Refresh(); };
        PasteBox.TextChanged += (_, _) => { if (Tabs.SelectedIndex == 2) Refresh(); };
        if (options is { Count: > 0 })
        {
            var items = options.ToArray();
            Targets.Visibility = Visibility.Visible;
            Targets.Items.Add("Frame " + (index + 1) + " · " + FrameSources.Name(row.Worker, index));
            foreach (var (obj, item) in items)
            {
                var kind = item.Source?.Definition == null && !obj.Function ? "Table or view" : obj.Kind;
                Targets.Items.Add(new string(' ', item.Depth * 3) + $"↳ {kind} · {obj.FullName}   ({item.Source?.Kind ?? "unresolved"})");
            }
            Targets.SelectedIndex = 0;
            Targets.SelectionChanged += (_, _) =>
            {
                int choice = Targets.SelectedIndex - 1;
                Target = choice < 0 ? null : items[choice].Key;
                var selected = choice < 0 ? current : items[choice].Value.Source;
                ResetButton.Content = Target == null ? "Reset to captured SQL" : "Remove manual definition";
                Array.Clear(drafts);
                Schema.Text = Target?.Schema ?? address.Schema;
                ObjectName.Text = Target?.Name ?? (ProcedureReader.Named(frame) ? address.Name : "");
                FileNameBox.Text = selected?.Kind == "From file" ? selected.Detail : "Choose a .sql or .txt file";
                PasteBox.Text = selected?.Kind == "Pasted SQL" ? selected.Definition ?? "" : "";
                Tabs.SelectedIndex = selected?.Kind switch { "From file" => 1, "Pasted SQL" => 2, _ => 0 };
                drafts[Tabs.SelectedIndex] = selected;
                Refresh();
            };
        }

        Closed += (_, _) => operation?.Cancel();
        Refresh();
    }

    private void Message(string text, Brush? fill = null, Brush? ink = null)
    {
        Status.Text = text;
        Status.ToolTip = text;
        Status.Foreground = ink ?? Brushes.DarkSlateGray;
        MessageBoxArea.Background = fill ?? Brushes.AliceBlue;
    }

    private void Refresh()
    {
        int tab = Tabs.SelectedIndex;
        if (tab < 0) return;
        bool paste = tab == 2;
        PasteBox.Visibility = ToggleButton.Visibility = paste ? Visibility.Visible : Visibility.Collapsed;
        ToggleButton.Content = "Preview match";
        if (paste)
        {
            drafts[2] = string.IsNullOrWhiteSpace(PasteBox.Text) ? null : new("Pasted SQL", PasteBox.Text, "Local text");
            PasteBox.Focus();
        }
        _ = ValidateAsync(tab);
    }

    private void Fetch(object sender, RoutedEventArgs e)
    {
        var (server, db, schema, name) = (Server.Text.Trim(), Database.Text.Trim(), Schema.Text.Trim(), ObjectName.Text.Trim());
        _ = ValidateAsync(0, async token => new SqlSource("SQL Server",
            await ProcedureReader.ReadAsync(server, db, schema, name, token), $"{server} / {db}.{schema}.{name}"));
    }

    private void Browse(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFileDialog { Filter = "SQL and text files|*.sql;*.txt|All files|*.*" };
        if (picker.ShowDialog(this) == true) LoadFile(picker.FileName);
    }

    internal void LoadFile(string path)
    {
        FileNameBox.Text = path;
        _ = ValidateAsync(1, async token => new SqlSource("From file",
            await File.ReadAllTextAsync(path, token), Path.GetFileName(path)));
    }

    private async Task ValidateAsync(int tab, Func<CancellationToken, Task<SqlSource>>? read = null)
    {
        operation?.Cancel();
        using var pending = new CancellationTokenSource();
        operation = pending;
        var token = pending.Token;
        ApplyButton.IsEnabled = ToggleButton.IsEnabled = false;
        Preview.Children.Clear();
        PreviewTitle.Text = tab == 2 ? "SQL editor" : "Source preview";
        try
        {
            if (read != null)
            {
                drafts[tab] = null;
                Message("Reading SQL source…");
                var result = await read(token);
                if (token.IsCancellationRequested) return;
                drafts[tab] = result;
            }
            var source = drafts[tab];
            if (string.IsNullOrWhiteSpace(source?.Definition))
            {
                Message(tab switch { 0 => "Check the connection fields and load a definition.",
                    1 => "Choose a non-empty SQL or text file.", _ => Target == null ? "Paste SQL to check it against the captured statement." : $"Paste the full definition of {Target.FullName}." });
                return;
            }
            var target = Target;
            Message(target == null ? "Matching the captured statement…" : "Checking dependency definition…");
            if (tab == 2) await Task.Delay(300, token);
            var sql = await Task.Run(() => target?.Preview(source.Definition) ?? SqlInspection.Create(frame, source.Definition, locks), token);
            if (token.IsCancellationRequested) return;
            var editor = new RichTextBox { IsReadOnly = true, FontFamily = new FontFamily("Consolas"),
                BorderThickness = new Thickness(0), VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            var starts = SqlSourceRenderer.Render(sql, editor, new SqlHighlights(), [], preview: true);
            Preview.Children.Add(new SqlLineNumbers(editor, starts, sql));
            Preview.Children.Add(editor);
            var label = FrameSources.MatchLabel(sql.Match);
            if (sql.Match == StatementMatch.Unverified)
                Message($"{label} · {sql.Status} Applying this source will show unverified SQL.", Brushes.MistyRose, Brushes.Firebrick);
            else if (sql.Match == StatementMatch.Partial)
                Message(sql.Status, LockColors.Requested, LockColors.RequestedText);
            else Message(sql.Status, LockColors.Held, LockColors.HeldText);
            ToggleButton.IsEnabled = ApplyButton.IsEnabled = true;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) when (ex is SqlException or IOException or UnauthorizedAccessException
            or ArgumentException or InvalidOperationException or TimeoutException)
        {
            if (!token.IsCancellationRequested) Message(ex.Message, Brushes.MistyRose, Brushes.Firebrick);
        }
        finally { if (operation == pending) operation = null; }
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
        if (ApplyButton.IsEnabled && drafts[Tabs.SelectedIndex] is { } source)
        {
            Selection = source;
            DialogResult = true;
        }
    }

    private void Reset(object sender, RoutedEventArgs e) => DialogResult = true;
}
