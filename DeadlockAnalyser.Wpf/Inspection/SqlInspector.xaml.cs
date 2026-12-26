using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DeadlockAnalyser.Core.Caching;
using DeadlockAnalyser.Core.Interfaces;
using DeadlockAnalyser.Core.Overview;
using DeadlockAnalyser.Shared.Dialogs;
using DeadlockAnalyser.Shared.SqlRendering;
using DeadlockAnalyser.Sources;
using DeadlockAnalyser.ViewModels.Inspection;

namespace DeadlockAnalyser.Inspection;

public partial class SqlInspector : Window
{
    private readonly SqlInspectorViewModel model;
    private readonly IDialogService dialogs;
    private readonly SqlHighlights highlights = new();
    internal bool SourceChanged => model.SourceChanged;

    public SqlInspector(IDialogService dialogs, ISqlDependencyReader dependencies, LockRow worker,
        string server, int? procedureFrame = null, ResolutionCache? cache = null)
    {
        this.dialogs = dialogs;
        model = new(dependencies, worker, server, procedureFrame, cache);
        InitializeComponent();
        DataContext = model;
        foreach (var frame in model.Frames)
        {
            var view = new InspectionFrameView { DataContext = frame };
            view.PreviewMouseDown += (_, _) => Select(frame.Index);
            view.GotKeyboardFocus += (_, _) => Select(frame.Index);
            Frames.Children.Add(view);
        }
        FramePicker.SelectedIndex = model.SelectedIndex;
        FramePicker.SelectionChanged += (_, _) =>
        {
            int index = FramePicker.SelectedIndex;
            if (index < 0 || index == model.SelectedIndex) return;
            model.Select(index);
            ShowSource();
            ((InspectionFrameView)Frames.Children[index]).BringIntoView();
        };
        Loaded += async (_, _) => await RefreshAsync();
        Closed += (_, _) => model.Dispose();
    }

    private void Select(int index)
    {
        if (index == model.SelectedIndex) return;
        model.Select(index, expand: false);
        FramePicker.SelectedIndex = index;
        ShowSource();
    }

    private void ShowSource()
    {
        if (model.Selected.Sql is { } sql)
            FrameSourceControls.Show(SourceBar, model.Selected.Source, sql);
        else SourceBar.Children.Clear();
    }

    private void ToggleFrames(object sender, RoutedEventArgs e) => model.ExpandAll(sender == ExpandAll);

    private async void LoadSource(object sender, RoutedEventArgs e)
    {
        if (FrameSourceControls.Choose(dialogs, this, model.Cache, model.Row, model.Server,
                model.SelectedIndex, model.DependencyOptions))
            await RefreshAsync(sourceChanged: true);
    }

    private void FocusResource(object sender, MouseEventArgs e) => highlights.Focus(((Border)sender).Tag as LockEntry);

    private void ClearResource(object sender, MouseEventArgs e) => highlights.Focus(null);

    private void ExpandLockDetails(object sender, RoutedEventArgs e)
    {
        if (sender is Expander { DataContext: LockReasonViewModel reason, Content: null } panel)
            panel.Content = new LockDetailsView { DataContext = reason.Details };
    }

    private async Task RefreshAsync(bool sourceChanged = false)
    {
        await model.RefreshAsync(sourceChanged);
        if (!IsLoaded) return;
        ShowSource();
        highlights.Clear();
        foreach (InspectionFrameView view in Frames.Children) view.Render(highlights);
    }
}
