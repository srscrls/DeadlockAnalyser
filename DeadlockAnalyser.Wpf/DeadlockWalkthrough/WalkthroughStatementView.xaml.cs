using DeadlockAnalyser.ViewModels.DeadlockWalkthrough;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DeadlockAnalyser.Core.Overview;
using DeadlockAnalyser.Shared;
using DeadlockAnalyser.Shared.SqlRendering;

namespace DeadlockAnalyser.DeadlockWalkthrough;

public partial class WalkthroughStatementView : UserControl
{
    internal WalkthroughStatementView(WalkthroughStatementViewModel model, SqlHighlights highlights)
    {
        InitializeComponent();
        DataContext = model;
        Heading.Visibility = model.Badge == null ? Visibility.Collapsed : Visibility.Visible;
        Heading.Background = model.Pending ? LockColors.Requested : LockColors.Held;
        Foreground = Badge.Background = model.Pending ? LockColors.RequestedText : LockColors.HeldText;
        Editor.Foreground = SystemColors.WindowTextBrush;
        var editor = Editor;
        var excerpt = model.Excerpt;
        var (sql, requests, focus) = model.View;
        bool requested = requests.Length > 0;
        int line = focus < 0 ? -1 : sql.LineAt(focus) - sql.FirstLine;
        editor.Document.LineHeight = excerpt ? 18 : 21;
        var starts = SqlSourceRenderer.Render(sql, editor, highlights, requests, focus);
        if (model.KeepAcquisitionVisible)
        {
            // Keep the earlier acquisition in view when both statements fit.
            editor.Loaded += (_, _) =>
            {
                editor.UpdateLayout();
                int first = sql.Acquisitions.FirstOrDefault()?.Start ?? focus;
                int top = sql.LineAt(first) - sql.FirstLine;
                int bottom = sql.LineAt(sql.End) - sql.FirstLine;
                double height = editor.Document.LineHeight;
                int visible = (int)(editor.ViewportHeight / height);
                int start = bottom - top + 1 <= visible ? top : line;
                editor.ScrollToVerticalOffset(Math.Max(0, start - 1) * height);
            };
        }
        if (excerpt && focus == 0) editor.Loaded += (_, _) => editor.ScrollToHome();
        EditorPanel.Children.Insert(0, new SqlLineNumbers(editor, starts, sql, line,
            requested ? LockColors.RequestedText : LockColors.HeldText));
    }
}
