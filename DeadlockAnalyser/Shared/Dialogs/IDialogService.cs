using System.Windows;
using DeadlockAnalyser.Core.Caching;
using DeadlockAnalyser.Core.Comparison;
using DeadlockAnalyser.Core.Cycles;
using DeadlockAnalyser.Core.Models;
using DeadlockAnalyser.Core.Overview;
using DeadlockAnalyser.Core.Resources.Keys;
using DeadlockAnalyser.Core.Resources;
using DeadlockAnalyser.Core.Sources;

namespace DeadlockAnalyser.Shared.Dialogs;

public interface IDialogService
{
    (DeadlockImportResult Result, string Server, bool AutoResolve)? ImportEvents(Window owner);

    DatabaseMapping? ChooseRestore(Window owner, DeadlockGraph graph, string server, DatabaseMapping? current);

    KeyCandidate? InspectResource(Window owner, string server, DeadlockGraph graph,
        ResourceDetails resource, KeyCandidate? expected, DatabaseMapping? mapping);

    bool InspectSql(Window owner, LockRow row, string server, int? frame, ResolutionCache cache);

    bool Walkthrough(Window owner, GraphDetails graph, CycleList cycles, int selected,
        IReadOnlyDictionary<int, KeyCandidate> values, string server, ResolutionCache cache, DeadlockGraph? capture);

    (SqlSource Selection, SqlDependency? Target)? ChooseSource(Window owner, LockRow row, string server,
        int index, SqlSource current, IReadOnlyDictionary<SqlDependency, (int Depth, SqlSource? Source)>? options, DatabaseMapping? mapping);
}
