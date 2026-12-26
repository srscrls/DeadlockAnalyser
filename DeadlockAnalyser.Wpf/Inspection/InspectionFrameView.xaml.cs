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
        Source.Visibility = frame.Sql == null ? Visibility.Collapsed : Visibility.Visible;
        Source.ShowFrame(frame, highlights);
    }
}
