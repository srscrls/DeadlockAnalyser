using DeadlockAnalyser.Core.Sql;
using DeadlockAnalyser.Core.Inspection;
using DeadlockAnalyser.Core.Overview;
using DeadlockAnalyser.ViewModels.Inspection;
using DeadlockAnalyser.ViewModels.Sources;

namespace DeadlockAnalyser.ViewModels.DeadlockWalkthrough;

public sealed record WalkthroughStatementViewModel(StatementView View, bool Excerpt, bool Pending,
    string? Badge = null, string? Name = null, string? Role = null, string? Tooltip = null,
    bool KeepAcquisitionVisible = false, string? TransactionLabel = null)
{
    internal static WalkthroughStatementViewModel Create(WalkthroughPaneViewModel pane, int index,
        LockEntry? entry = null, SqlInspection? dependency = null, bool showHeading = true)
    {
        var stack = pane.Inspection.Stack;
        var view = dependency == null
            ? StatementView.ForFrame(stack, index, pane.Owner, pane.Wait, entry != null)
            : StatementView.ForDependency(dependency, entry!);
        var source = stack.Sources[index];
        var transaction = dependency == null ? source.Transaction?.Label ?? source.InheritedTransaction : null;
        if (entry == null || !showHeading)
            return new(view, entry != null, view.Requests.Length > 0,
                KeepAcquisitionVisible: entry == null && view.Requests.Any(stack.Dependencies.ContainsKey),
                TransactionLabel: transaction);

        var origin = pane.Inspection.Sources[index];
        var fullName = dependency?.Status ?? FrameSources.Name(pane.Row.Worker, index);
        var name = dependency != null ? "Likely via " + dependency.Status.Split(" · ").Last()
            : SqlObjectName.ShortLabel(fullName);
        return new(view, true, entry.Pending,
            dependency?.ObjectKind.ToUpperInvariant() ?? $"FRAME {index + 1}   {source.ObjectKind.ToUpperInvariant()}",
            name, dependency != null ? entry.Reference + " · " + entry.Mode : entry.Pending ? "Waiting" : "Likely acquisition",
            $"{fullName}\n{origin.Kind} · {origin.Detail}\n{source.Status}", TransactionLabel: transaction);
    }
}
