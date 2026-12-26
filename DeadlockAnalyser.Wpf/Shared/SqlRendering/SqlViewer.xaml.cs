using System.Windows;
using System.Windows.Controls;
using DeadlockAnalyser.ViewModels.Inspection;
using DeadlockAnalyser.Core.Inspection;
using DeadlockAnalyser.Core.Overview;

namespace DeadlockAnalyser.Shared.SqlRendering;

public partial class SqlViewer : UserControl
{
    private Action? position;

    public SqlViewer()
    {
        InitializeComponent();
        Editor.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, _) => RefreshNumbers()));
        Editor.SizeChanged += (_, _) => RefreshNumbers();
        Editor.Loaded += (_, _) => PositionEditor();
    }

    private void RefreshNumbers() => (Gutter.Content as SqlLineNumbers)?.InvalidateVisual();

    private void PositionEditor()
    {
        position?.Invoke();
        RefreshNumbers();
    }

    internal void ShowPreview(SqlInspection? sql) =>
        Render(sql, new SqlHighlights(), [], showNumbers: true, preview: true);

    internal void ShowFrame(InspectionFrameViewModel frame, SqlHighlights highlights)
    {
        Editor.Padding = new Thickness(6);
        Render(frame.Sql, highlights, frame.Requests, frame.ShowNumbers);
    }

    internal void ShowStatement(StatementView view, SqlHighlights highlights, bool excerpt, bool keepAcquisitionVisible)
    {
        Editor.Padding = new Thickness(4);
        Editor.Document.LineHeight = excerpt ? 18 : 21;
        Render(view.Sql, highlights, view.Requests, showNumbers: true, focus: view.Focus,
            scrollHome: excerpt && view.Focus == 0, keepAcquisitionVisible: keepAcquisitionVisible);
    }

    private void Render(SqlInspection? sql, SqlHighlights highlights, LockEntry[] requests,
        bool showNumbers, int? focus = null, bool scrollHome = false,
        bool keepAcquisitionVisible = false, bool preview = false)
    {
        position = null;
        Gutter.Content = null;
        Editor.Document.Blocks.Clear();
        if (sql == null) return;

        var (starts, anchor) = SqlSourceRenderer.Render(sql, Editor.Document, highlights, requests, focus, preview);
        int line = focus is >= 0 ? sql.LineAt(focus.Value) - sql.FirstLine : -1;
        if (showNumbers)
            Gutter.Content = new SqlLineNumbers(Editor, starts, sql, line,
                requests.Length > 0 ? LockColors.RequestedText : LockColors.HeldText);

        // Keep only the current document's scroll target across collapse and reload.
        position = () =>
        {
            Editor.ScrollToHome();
            if (scrollHome) return;
            if (keepAcquisitionVisible && focus is int offset)
                ShowBoth(sql, offset, line);
            else
                anchor?.BringIntoView();
        };
        if (Editor.IsLoaded) PositionEditor();
    }

    private void ShowBoth(SqlInspection sql, int focus, int line)
    {
        Editor.UpdateLayout();
        int first = sql.Acquisitions.FirstOrDefault()?.Start ?? focus;
        int top = sql.LineAt(first) - sql.FirstLine;
        int bottom = sql.LineAt(sql.End) - sql.FirstLine;
        double height = Editor.Document.LineHeight;
        int visible = (int)(Editor.ViewportHeight / height);
        int start = bottom - top + 1 <= visible ? top : line;
        Editor.ScrollToVerticalOffset(Math.Max(0, start - 1) * height);
    }
}
