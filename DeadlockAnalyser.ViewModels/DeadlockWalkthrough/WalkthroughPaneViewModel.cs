using DeadlockAnalyser.Core.Inspection;
using DeadlockAnalyser.Core.Overview;
using DeadlockAnalyser.ViewModels.Inspection;
using DeadlockAnalyser.ViewModels.Sources;

namespace DeadlockAnalyser.ViewModels.DeadlockWalkthrough;

public sealed class WalkthroughPaneViewModel
{
    public LockRow Row { get; }
    public InspectionResult Inspection { get; }
    public bool IsVictim { get; }
    public string State { get; }
    public WalkthroughCardViewModel HeldCard { get; }
    public WalkthroughCardViewModel RequestedCard { get; }
    public LockEntry? Owner => HeldCard.Entry;
    public LockEntry? Wait => RequestedCard.Entry;
    public string[] Frames { get; }
    public int SelectedIndex { get; private set; }
    public bool ShowBoth { get; set; } = true;
    public SqlInspection[] Dependencies => SelectedIndex == 0 && Wait != null &&
        Inspection.Stack.Dependencies.TryGetValue(Wait, out var chain) ? chain : [];
    public string ToggleLabel => Dependencies.Length > 0 ? "Show dependency" : "Both statements";
    public bool SeparateFrames => HeldFrame != null && RequestedFrame != null && HeldFrame != RequestedFrame;
    public bool CanToggle => Dependencies.Length > 0 || SeparateFrames;
    private int? HeldFrame => FrameFor(Owner);
    private int? RequestedFrame => FrameFor(Wait);
    private int? FrameFor(LockEntry? entry) => entry != null &&
        Inspection.Stack.Matches.TryGetValue(entry, out var match) ? match.FrameIndex : null;

    internal WalkthroughPaneViewModel(LockRow row, InspectionResult inspection, LockEntry? owner,
        LockEntry? wait, bool victim, string blocker, WalkthroughPaneViewModel? previous)
    {
        Row = row;
        Inspection = inspection;
        IsVictim = victim;
        State = victim ? "VICTIM · rolled back" : wait != null ? $"Waiting for {blocker}" :
            owner == null ? "Ready" : owner.Pending ? "Queued" : owner.Exchange ? "Exchange owner" : $"Holding {owner.Mode}";
        HeldCard = new(owner, inspection.Stack, row.Worker, "No lock acquired yet");
        RequestedCard = new(wait, inspection.Stack, row.Worker, "No request yet");
        Frames = inspection.Sources.Select((_, i) => $"Frame {i + 1} · {FrameSources.Name(row.Worker, i)}").ToArray();
        SelectedIndex = FrameFor(wait ?? owner) ?? 0;
        if (previous?.Row == row)
        {
            SelectedIndex = previous.SelectedIndex;
            ShowBoth = previous.ShowBoth;
        }
    }

    public void SelectFrame(int index)
    {
        if ((uint)index >= Frames.Length || SelectedIndex == index) return;
        SelectedIndex = index;
        ShowBoth = false;
    }

    public WalkthroughStatementViewModel[] Statements()
    {
        if (ShowBoth && Dependencies.Length == 0 && SeparateFrames)
            return [WalkthroughStatementViewModel.Create(this, HeldFrame!.Value, Owner),
                WalkthroughStatementViewModel.Create(this, RequestedFrame!.Value, Wait)];
        return [WalkthroughStatementViewModel.Create(this, SelectedIndex)];
    }

    public WalkthroughStatementViewModel DependencyAt(int level) =>
        WalkthroughStatementViewModel.Create(this, SelectedIndex, Wait, Dependencies[level], Dependencies.Length == 1);
}
