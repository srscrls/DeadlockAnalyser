using DeadlockAnalyser.ViewModels.DeadlockWalkthrough;
using System.Windows;
using System.Windows.Controls;
using DeadlockAnalyser.Shared;
using DeadlockAnalyser.Shared.SqlRendering;

namespace DeadlockAnalyser.DeadlockWalkthrough;

public partial class WalkthroughStatementView : UserControl
{
    internal WalkthroughStatementView(WalkthroughStatementViewModel model, SqlHighlights highlights, Action? inspect = null)
    {
        InitializeComponent();
        DataContext = model;
        Procedure.Visibility = inspect == null ? Visibility.Collapsed : Visibility.Visible;
        PlainName.Visibility = inspect == null ? Visibility.Visible : Visibility.Collapsed;
        Procedure.Click += (_, _) => inspect?.Invoke();
        Transaction.Visibility = model.TransactionLabel == null ? Visibility.Collapsed : Visibility.Visible;
        Heading.Visibility = model.Badge == null ? Visibility.Collapsed : Visibility.Visible;
        Heading.Background = model.Pending ? LockColors.Requested : LockColors.Held;
        Foreground = Badge.Background = model.Pending ? LockColors.RequestedText : LockColors.HeldText;
        Source.ShowStatement(model.View, highlights, model.Excerpt, model.KeepAcquisitionVisible);
    }
}
