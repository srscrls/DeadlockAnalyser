using System.Windows.Controls;
using System.Windows;
using DeadlockAnalyser.ViewModels.Inspection;
using DeadlockAnalyser.Shared.SqlRendering;

namespace DeadlockAnalyser.Inspection;

public partial class InspectionFrameView : UserControl
{
    public InspectionFrameView() => InitializeComponent();

    internal void Render(SqlHighlights highlights)
    {
        var frame = (InspectionFrameViewModel)DataContext;
        if (Source.Children[0] is SqlLineNumbers) Source.Children.RemoveAt(0);
        Editor.Document.Blocks.Clear();
        Source.Visibility = frame.Sql == null ? Visibility.Collapsed : Visibility.Visible;
        if (frame.Sql == null) return;
        var starts = SqlSourceRenderer.Render(frame.Sql, Editor, highlights, frame.Requests);
        if (frame.ShowNumbers) Source.Children.Insert(0, new SqlLineNumbers(Editor, starts, frame.Sql));
    }
}
