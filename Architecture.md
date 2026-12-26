# Finding your way around DeadlockAnalyser

Start with [App.xaml.cs](DeadlockAnalyser/App.xaml.cs) for service registration and [Shell/MainWindow.xaml](DeadlockAnalyser/Shell/MainWindow.xaml) for the tabs. The startup project and executable are both still named DeadlockAnalyser.

## Where to make a change

Paths in the first column are under the WPF project. The second column lists the corresponding folders under DeadlockAnalyser.Core.

| WPF feature | Core logic | What belongs here |
| --- | --- | --- |
| Shell | Models, Comparison | Main window, file and event imports, selection and navigation |
| Overview | Overview, Cycles, Caching | Worker cards, arrows, active cycle, lookup coordination |
| Processes | Overview | Process selection and SQL inspection |
| Resources | Resources/Keys, Resources/Pages | Resource list, record and page windows |
| Analysis | Analysis | Pattern reports, evidence and suggested changes |
| Comparison | Comparison | Grouping, matching and comparing captures |
| DeadlockWalkthrough | DeadlockWalkthrough | Cycle playback and per-worker panes |
| Inspection | Inspection | SQL statements, lock explanations and transaction scope |
| Sources | Sources | SQL selection, frames, views and functions |
| ExtendedEvents | Interfaces | Event import options and progress |
| DatabaseMappingUI | Resources, Caching | Choosing and validating a restored database |
| Shared | — | Dialogs, file pickers, colours and SQL rendering |

Each tab owns its layout and local interactions in a UserControl. Start with [LockOverview](DeadlockAnalyser/Overview/LockOverview.xaml), [ProcessesView](DeadlockAnalyser/Processes/ProcessesView.xaml), [ResourcesView](DeadlockAnalyser/Resources/ResourcesView.xaml), [AnalysisView](DeadlockAnalyser/Analysis/AnalysisView.xaml) or [ComparisonView](DeadlockAnalyser/Comparison/ComparisonView.xaml). Each control's code-behind sits beside its XAML.

[MainWindow](DeadlockAnalyser/Shell/MainWindow.xaml.cs) coordinates the selected deadlock, cycle changes and requests to open other windows. The shell hosts the injected Overview control and connects the other four controls through XAML. [MainWindow.Import.cs](DeadlockAnalyser/Shell/MainWindow.Import.cs) handles imports and passes the batch to Comparison. The tests mirror the Core folders.

## Project boundaries

- **Core** owns the model, deterministic analysis, cache and [external resource interfaces](DeadlockAnalyser.Core/Interfaces). It has no SQL client, WPF or filesystem dependency.
- **Parsing** reads deadlock XML from a stream supplied by the caller. It references Core.
- **Infrastructure** implements the external readers and references Core and Parsing. [FileSystem](DeadlockAnalyser.Infrastructure/FileSystem) opens files. [SqlServer](DeadlockAnalyser.Infrastructure/SqlServer) contains all database operations.
- **DeadlockAnalyser** contains WPF. Only startup references concrete Infrastructure services. The views receive interfaces through their constructors. [DialogService](DeadlockAnalyser/Shared/Dialogs/DialogService.cs) combines those services with the selected graph, worker and cache when opening a modal window.
- **Tests** references Parsing and Core. Run `dotnet test DeadlockAnalyser.sln` without connecting to a database.

## Trace a lookup

1. Overview selects a graph and its resolution cache. Mapped graphs use an independent cache.
2. Overview requests a key through IKeyRecordReader. The SQL Server implementation checks the original wait, mapping and current catalog before reading matching keys. Record windows use the same reader to fetch the complete row.
3. The SQL connection factory returns a fresh unopened connection for each operation. The reader opens and disposes it. Stateless readers are shared. Connections and the resolution cache are never registered as singletons.
4. [Static SQL](DeadlockAnalyser.Infrastructure/SqlServer/Queries) is embedded during the build. Keep variable identifiers and filter validation in the reader and pass values as parameters. The dynamic key projection and DBCC PAGE command remain in C#.
5. Results return to the selected graph. The same cached values feed Overview, Analysis, Resources and the walkthrough.

## Adding another external reader

Define a narrow contract under Core/Interfaces using application types. Implement it under Infrastructure, register the pair in App.xaml.cs, then inject the interface into the consumer. Use IFilePicker for native file selection and IDialogService for modal interactions. Pass cancellation tokens through to the provider. Keep credentials, connections and SQL commands out of the view and Core.
