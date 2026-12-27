using DeadlockAnalyser.ViewModels.DeadlockWalkthrough;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DeadlockAnalyser.Core.Overview;
using DeadlockAnalyser.Shared;
using DeadlockAnalyser.Inspection;
using System.Windows.Input;

namespace DeadlockAnalyser.DeadlockWalkthrough;

public partial class WalkthroughCardView : UserControl
{
    public WalkthroughCardView() => InitializeComponent();

    internal event Action<LockEntry>? InspectResource;
    internal event Action<int?>? InspectSql;
    internal LockEntry? Entry => (DataContext as WalkthroughCardViewModel)?.Entry;

    internal void Display(WalkthroughCardViewModel card)
    {
        Explanation.IsOpen = false;
        DataContext = card;
        Placeholder.Visibility = card.Entry == null ? Visibility.Visible : Visibility.Collapsed;
        Details.Visibility = card.Entry == null ? Visibility.Collapsed : Visibility.Visible;
        Link.Visibility = card.Clickable ? Visibility.Visible : Visibility.Collapsed;
        Plain.Visibility = card.Clickable ? Visibility.Collapsed : Visibility.Visible;
        Surface.Background = card.Entry switch
        {
            null => Brushes.White,
            { Exchange: true } => Brushes.Lavender,
            { Pending: true } => LockColors.Requested,
            _ => LockColors.Held
        };
        Foreground = card.Entry?.Exchange == true ? Brushes.Indigo :
            card.Entry?.Pending == true ? LockColors.RequestedText : LockColors.HeldText;
    }

    private void Explain(object sender, RoutedEventArgs e)
    {
        if (DataContext is not WalkthroughCardViewModel { Explanation: { } details }) return;
        Body.Content = new LockDetailsView { DataContext = details };
        Body.ScrollToTop();
        Explanation.IsOpen = true;
    }

    private void FocusExplanation(object sender, EventArgs e) => DismissButton.Focus();
    private void ClearExplanation(object sender, EventArgs e) => Body.Content = null;
    private void CloseExplanation(object sender, RoutedEventArgs e)
    {
        Explanation.IsOpen = false;
        Info.Focus();
    }

    private void Dismiss(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        e.Handled = true;
        CloseExplanation(sender, e);
    }

    private void OpenInspector(object sender, RoutedEventArgs e)
    {
        Explanation.IsOpen = false;
        InspectSql?.Invoke((DataContext as WalkthroughCardViewModel)?.FrameIndex);
    }

    private void OpenResource(object sender, RoutedEventArgs e)
    {
        if (Entry is { } entry) InspectResource?.Invoke(entry);
    }
}
