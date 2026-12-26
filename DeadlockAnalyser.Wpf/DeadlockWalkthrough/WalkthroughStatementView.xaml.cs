using DeadlockAnalyser.ViewModels.DeadlockWalkthrough;
using System.Windows;
using System.Windows.Controls;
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
        Source.ShowStatement(model.View, highlights, model.Excerpt, model.KeepAcquisitionVisible);
    }
}
