using DeadlockAnalyser.ViewModels.DeadlockWalkthrough;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DeadlockAnalyser.Core.Overview;
using DeadlockAnalyser.Shared;

namespace DeadlockAnalyser.DeadlockWalkthrough;

public partial class WalkthroughCardView : UserControl
{
    public WalkthroughCardView() => InitializeComponent();

    internal event Action<LockEntry>? InspectResource;
    internal LockEntry? Entry => (DataContext as WalkthroughCardViewModel)?.Entry;

    internal void Display(WalkthroughCardViewModel card)
    {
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

    private void OpenResource(object sender, RoutedEventArgs e)
    {
        if (Entry is { } entry) InspectResource?.Invoke(entry);
    }
}
