namespace DeadlockAnalyser.ViewModels.DeadlockWalkthrough;

public sealed record WalkthroughProgressViewModel(int Index, string Label, bool Current, bool Future,
    bool Outcome, bool Pending);
