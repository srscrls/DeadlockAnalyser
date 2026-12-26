using System.Windows;
using DeadlockAnalyser.Core.Overview;

namespace DeadlockAnalyser.Shell;

public partial class MainWindow
{
    private void InspectProcess(object sender, RoutedEventArgs e)
    {
        if (Workers.SelectedItem is ProcessDetails worker) InspectWorker(worker);
    }

    internal void InspectWorker(ProcessDetails worker, int? procedureFrame = null, string? server = null)
    {
        if (Summary.SelectedItem is not GraphRow source) return;
        var keys = Overview.Cache.Keys(source.Graph, server ?? Overview.KeyServer.Text.Trim());
        var row = LockRow.Build(new GraphDetails(source.Graph), keyValues: keys).First(r => ReferenceEquals(r.Worker.Process, worker.Process));
        if (dialogs.InspectSql(this, row, server ?? Overview.KeyServer.Text.Trim(), procedureFrame, Overview.Cache))
            Overview.RefreshStatements();
    }
}
