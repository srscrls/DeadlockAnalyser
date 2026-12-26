# Finding your way around DeadlockAnalyser

Start with [App.xaml.cs](DeadlockAnalyser.Wpf/App.xaml.cs) for service registration and [Shell/MainWindow.xaml](DeadlockAnalyser.Wpf/Shell/MainWindow.xaml) for the tabs. The startup project is `DeadlockAnalyser.Wpf` and produces `DeadlockAnalyser.exe`.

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

Each tab owns its layout and local interactions in a UserControl. Start with [LockOverview](DeadlockAnalyser.Wpf/Overview/LockOverview.xaml), [ProcessesView](DeadlockAnalyser.Wpf/Processes/ProcessesView.xaml), [ResourcesView](DeadlockAnalyser.Wpf/Resources/ResourcesView.xaml), [AnalysisView](DeadlockAnalyser.Wpf/Analysis/AnalysisView.xaml) or [ComparisonView](DeadlockAnalyser.Wpf/Comparison/ComparisonView.xaml). Each control's code-behind sits beside its XAML.

[MainWindow](DeadlockAnalyser.Wpf/Shell/MainWindow.xaml.cs) coordinates the selected deadlock, cycle changes and requests to open other windows. The shell hosts the injected Overview control and connects the other four controls through XAML. [MainWindow.Import.cs](DeadlockAnalyser.Wpf/Shell/MainWindow.Import.cs) handles imports and passes the batch to Comparison. [ShellViewModel](DeadlockAnalyser.ViewModels/Shell/ShellViewModel.cs) holds the selected graph, cycle list, import summary and server options.

## Where tab behaviour lives

The folders in [DeadlockAnalyser.ViewModels](DeadlockAnalyser.ViewModels) match the WPF feature folders. Start in the view model for decisions about what to show. Start in the WPF control for layout, scrolling, events, dialogs and the lifetime of asynchronous operations.

| View model | Responsibilities |
| --- | --- |
| Overview | Cycle choices, initial selection, walkthrough eligibility, lock rows, steps and headline |
| Processes | Worker list, victim selection and ECID visibility |
| Resources | Resource rows, resolved key badges, owner and waiter details and optional columns |
| Analysis | Cycle labels, incomplete results and reports with current key values |
| Comparison | Matching graphs, default pair, differences and selection hints |

When changing the database mapping, rebuild the Overview selection even if the cycle labels are identical. Otherwise WPF can keep the previous selection and skip refreshing the displayed rows. The regression tests for presentation logic live in [Tests/ViewModels](DeadlockAnalyser.Tests/ViewModels).

## Project boundaries

- **Core** owns the model, deterministic analysis, cache and [external resource interfaces](DeadlockAnalyser.Core/Interfaces). It has no SQL client, WPF or filesystem dependency.
- **ViewModels** references only Core. The shell and tab view models run without WPF or a database.
- **Infrastructure** implements the external readers and references Core. [FileSystem](DeadlockAnalyser.Infrastructure/FileSystem) opens files. [SqlServer](DeadlockAnalyser.Infrastructure/SqlServer) contains all database operations.
- **DeadlockAnalyser.Wpf** contains WPF. Only startup references concrete Infrastructure services. The views receive interfaces through their constructors. [DialogService](DeadlockAnalyser.Wpf/Shared/Dialogs/DialogService.cs) combines those services with the selected graph, worker and cache when opening a modal window.
- **Tests** uses ViewModels, Infrastructure and Core. Run `dotnet test DeadlockAnalyser.sln` without connecting to a database.

## Trace an XML import

File imports and Extended Events supply streams to [IDeadlockXmlReader](DeadlockAnalyser.Core/Interfaces/IDeadlockXmlReader.cs). The caller owns the stream. [DeadlockXmlReader](DeadlockAnalyser.Infrastructure/Xml/DeadlockXmlReader.cs) handles XML encoding, document limits, DTD restrictions, the known closing-tag repair and escaped event reports. It applies the same reader settings to nested and repaired XML.

For each deadlock element, [DeadlockGraphParser](DeadlockAnalyser.Core/Parsing/DeadlockGraphParser.cs) validates graph structure and maps victims, workers, frames, resources and requests to Core models. Test stream handling in Tests/Infrastructure/Xml and element mapping in Tests/Parsing.

## Trace an Analysis report

[PatternReport.Build](DeadlockAnalyser.Core/Analysis/PatternReport.cs) assembles the Analysis tab for one selected cycle. The report keeps its public shape so WPF and the view models can continue using the same bindings.

1. [CycleFacts](DeadlockAnalyser.Core/Analysis/Detection/CycleFacts.cs) collects the selected edges, distinct resources, conversion and queue evidence, and key identities.
2. [PatternDetector](DeadlockAnalyser.Core/Analysis/Detection/PatternDetector.cs) chooses a primary pattern. Exchanges take priority, followed by queued owners. A conversion can be secondary evidence for a lookup or opposite key access. Page and range rules run before generic ordering.
3. [SqlSuggestions](DeadlockAnalyser.Core/Analysis/Sql/SqlSuggestions.cs) supplies test hints and delegates covering index generation to [CoveringIndex](DeadlockAnalyser.Core/Analysis/Sql/CoveringIndex.cs). Resolved index metadata can change the suggested SQL without changing the detected pattern.
4. [RecommendationBuilder](DeadlockAnalyser.Core/Analysis/Recommendations/RecommendationBuilder.cs) builds ordered, pattern-specific recommendations and supplementary checks. PatternReport formats the evidence, victim and worker rows.

The separate CycleAnalysis text API includes all matching owner entries. Its explanations and recommendations live in [DetailedCycleAdvice](DeadlockAnalyser.Core/Analysis/Recommendations/DetailedCycleAdvice.cs). Test overlapping rules in [PatternDetectorTests](DeadlockAnalyser.Tests/Analysis/PatternDetectorTests.cs) and user-visible output in [PatternReportTests](DeadlockAnalyser.Tests/Analysis/PatternReportTests.cs).

## Trace a lookup

1. Overview creates a [ResolutionSession](DeadlockAnalyser.ViewModels/Overview/ResolutionSession.cs) per import. The session selects the original cache or a separate cache for each mapped graph. Removing a mapping discards that graph’s restored cache.
2. [KeyLookup](DeadlockAnalyser.ViewModels/Overview/KeyLookup.cs) skips cached resources and requests missing keys through IKeyRecordReader. The SQL Server implementation checks the original wait, mapping and current catalog before reading matching keys. Record windows use the same reader to fetch the complete row.
3. The SQL connection factory returns a fresh unopened connection for each operation. The reader opens and disposes it. Stateless readers are shared. Connections and the resolution cache are never registered as singletons.
4. [Static SQL](DeadlockAnalyser.Infrastructure/SqlServer/Queries) is embedded during the build. Keep variable identifiers and filter validation in the reader and pass values as parameters. The dynamic key projection and DBCC PAGE command remain in C#.
5. Results return to the selected graph. The same cached values feed Overview, Analysis, Resources and the walkthrough.

## Trace a SQL statement

[ProcedureLookup](DeadlockAnalyser.ViewModels/Overview/ProcedureLookup.cs) collects missing procedure definitions, reads each distinct address once per lookup with up to three concurrent requests, then inspects each worker. Cached-only mode performs no database reads. [OverviewResolutionViewModel](DeadlockAnalyser.ViewModels/Overview/OverviewResolutionViewModel.cs) coordinates the two independent operations on the UI dispatcher. Changing graph, server or mapping detaches both operations before cancellation. Cancelling only key lookup retains completed keys and leaves statement matching running. The view model publishes key snapshots for other tabs and updates statement badges as a batch. The control handles dialogs, grid selection, arrows and display updates.

[FrameSources](DeadlockAnalyser.ViewModels/Sources/FrameSources.cs) selects explicit frame choices first, followed by cached definitions and captured SQL. [FrameSourceControls](DeadlockAnalyser.Wpf/Sources/FrameSourceControls.cs) opens the source dialog and displays match badges.

SQL inspection and Walkthrough each own an [InspectionService](DeadlockAnalyser.ViewModels/Inspection/InspectionService.cs). It snapshots the sources, matches statements and resolves dependencies. Each result carries the sources used to build its stack. Repeated steps reuse work for the same lock row. Changing a source invalidates that row, changing cycles resets the service, and closing the window cancels outstanding reads. Only the latest request can publish results.

[SqlInspection](DeadlockAnalyser.Core/Inspection/SqlInspection.cs) calculates original statement and gutter lines. [StatementView](DeadlockAnalyser.ViewModels/Inspection/StatementView.cs) selects the highlights visible at a walkthrough step. [SqlExcerpt](DeadlockAnalyser.Core/Inspection/SqlExcerpt.cs) adjusts offsets for the selected text while retaining original line numbers. The WPF controls handle colours, layout and scrolling.

## SQL and lock inspection

[SqlInspectorViewModel](DeadlockAnalyser.ViewModels/Inspection/SqlInspectorViewModel.cs) owns the selected frame, expansion state, inspection lifetime and source refresh. [InspectionFrameViewModel](DeadlockAnalyser.ViewModels/Inspection/InspectionFrameViewModel.cs) supplies the heading, matching lock summaries, scopes and SQL for one frame. [InspectionFrameView](DeadlockAnalyser.Wpf/Inspection/InspectionFrameView.xaml) renders the frame heading and delegates SQL display to the shared viewer.

Each [LockReasonViewModel](DeadlockAnalyser.ViewModels/Inspection/LockReasonViewModel.cs) provides a lock heading and statement summary. Expanding a reason creates its [LockDetailsViewModel](DeadlockAnalyser.ViewModels/Inspection/LockDetailsViewModel.cs) and [LockDetailsView](DeadlockAnalyser.Wpf/Inspection/LockDetailsView.xaml) on demand. Conflict rules and mode explanations remain in Core. The window coordinates focus, hover highlighting, scrolling and the SQL source dialog.

## Deadlock Walkthrough

[WalkthroughSequence](DeadlockAnalyser.Core/DeadlockWalkthrough/WalkthroughSequence.cs) reconstructs the steps from the selected cycle. [WalkthroughViewModel](DeadlockAnalyser.ViewModels/DeadlockWalkthrough/WalkthroughViewModel.cs) controls navigation, progress, arrow visibility, confidence and the outcome. Its InspectionService reuses worker inspections across steps and resets when the cycle changes.

[WalkthroughPaneViewModel](DeadlockAnalyser.ViewModels/DeadlockWalkthrough/WalkthroughPaneViewModel.cs) selects the active frame, chooses between a single frame, separate acquisition and waiting statements, or dependency SQL, and supplies both resource cards. Loading SQL refreshes the affected worker while preserving the step and frame selections.

[WalkthroughWindow](DeadlockAnalyser.Wpf/DeadlockWalkthrough/WalkthroughWindow.xaml) coordinates the two panes and their hover highlights. [WalkthroughCardView](DeadlockAnalyser.Wpf/DeadlockWalkthrough/WalkthroughCardView.xaml) provides resource links. [WalkthroughStatementView](DeadlockAnalyser.Wpf/DeadlockWalkthrough/WalkthroughStatementView.xaml) renders statement headers and passes the current statement to the shared viewer. See [WalkthroughViewModelTests](DeadlockAnalyser.Tests/ViewModels/WalkthroughViewModelTests.cs) for playback and source selection scenarios.

## Adding another external reader

Define a narrow contract under Core/Interfaces using application types. Implement it under Infrastructure, register the pair in App.xaml.cs, then inject the interface into the consumer. Use IFilePicker for native file selection and IDialogService for modal interactions. Pass cancellation tokens through to the provider. Keep credentials, connections and SQL commands out of the view and Core.

## Load SQL Source

Both SQL inspection and Deadlock Walkthrough use the same source dialog.
`ViewModels/Sources/SqlSourceViewModel` manages target selection, independent tab drafts,
cancellation and validation. The WPF window handles the file picker and renders the preview.
`ISqlDefinitionReader` and `ISqlFileReader` perform external reads.

Use `SqlSource.Type` and `SqlObjectAddress` for decisions. `Kind` and `Detail` are display labels.
Captured SQL explicitly overrides automatic loading. A table and an unavailable module definition
can also have no SQL text. Manual reads of a mapped restore check its expected database ID.

## Shared SQL viewer

[SqlViewer](DeadlockAnalyser.Wpf/Shared/SqlRendering/SqlViewer.xaml.cs) hosts the read-only editor
and optional line gutter for inspection frames, walkthrough statements and SQL source previews.
It owns scroll positioning and subscribes to editor events once per viewer.
`SqlSourceRenderer` builds the document and returns line positions and the preferred scroll target.
`SqlLineNumbers` draws the gutter and transaction markers. Each inspection window or walkthrough
pane shares a `SqlHighlights` instance across its viewers so resource hover can span frames.

## SQL inspection

[SqlInspection.Create](DeadlockAnalyser.Core/Inspection/SqlInspection.cs) remains the entry point for
frames and source previews. [SqlInspectionBuilder](DeadlockAnalyser.Core/Inspection/SqlInspectionBuilder.cs)
assembles each result from the following components.

- `ParsedSql` collects ScriptDom tokens and references. Recovery of an incomplete OPTION clause keeps original offsets.
- `SqlStatementMatcher` chooses the statement range and confidence. A line hint alone is unverified.
- `SqlResourceMatcher` finds table and index spans and flags tentative matches in incomplete SQL.
- `LockAcquisitionDetector` gathers plausible held locks. Only unambiguous candidates are displayed as acquisitions.
- `SqlScopeDetector` locates trigger bodies and transaction boundaries.
- `SqlLockExplanation` formats statement evidence and shares operation descriptions with `LockExplanation`.

The result retains source line mapping. `StackInspection` combines results across frames.

## SQL Server object names

Use [SqlObjectNameParser](DeadlockAnalyser.Core/Sql/SqlObjectNameParser.cs) for multipart names in
deadlock XML. Feed decoded ScriptDom identifiers directly to `FromParts`. A period inside brackets
or double quotes belongs to the identifier. Unquoted periods separate parts, so missing delimiters
in a capture can leave the original name ambiguous. Malformed delimited names are skipped for lookup.

[SqlObjectName](DeadlockAnalyser.Core/Sql/SqlObjectName.cs) keeps server, database, schema and
object separate. `Qualified` formats dependency keys consistently for manual and SQL Server sources.
These labels are for display and lookup only. Database commands still use individual parameters.
The selected connection and restore mapping determine where to read SQL.

[SqlObjectNameMatcher](DeadlockAnalyser.Core/Sql/SqlObjectNameMatcher.cs) uses three rules.

- SQL references may omit qualifiers. Compare supplied parts case-insensitively.
- Dependencies require matching qualification, ignoring case.
- Captured resources retain ordinal comparisons after decoding delimiters.

## Integration tests

[DeadlockAnalyser.IntegrationTests](DeadlockAnalyser.IntegrationTests/README.md) uses NUnit and the WPF application's service registrations. The default run uses synthetic XML and the bundled simulation captures. Local runsettings enable private XML, SQL Server, Extended Events and restored database checks. The WPF assembly grants this test project access to the internal walkthrough constructor.

## SQL Server dialogs

[ExtendedEventsViewModel](DeadlockAnalyser.ViewModels/ExtendedEvents/ExtendedEventsViewModel.cs) validates the server and event limits and publishes successful imports.
[RestoreDatabaseViewModel](DeadlockAnalyser.ViewModels/Restore/RestoreDatabaseViewModel.cs) lists target databases and publishes verified mappings. Changing servers clears the previous destination.
Both use [SqlDialogViewModel](DeadlockAnalyser.ViewModels/Shared/SqlDialogViewModel.cs) to keep one request active, restore editing after a failed read and discard late results after disposal. WPF owns modal completion and leaves Cancel available during reads.

## Asynchronous operation ownership

[AsyncOperation](DeadlockAnalyser.ViewModels/Shared/AsyncOperation.cs) tracks one independent activity
on the UI dispatcher. Overview uses separate instances for keys and statements. SQL source previews,
database dialogs, page and record reads, and shell file imports follow the same ownership rules.

- Start a run in a `using` scope and pass its token to the reader. Starting a replacement detaches the earlier run before signalling cancellation.
- Check `CanPublish` after awaiting. Call `Finish()` before announcing that controls are available if the UI needs an explicit notification.
- `Cancel()` keeps the current owner so Overview can report partial keys. `Discard()` drops ownership immediately on a selection change, window close or cancelled import.
- SQL inspection and walkthrough share cached tasks across steps. Their inspection service retains its revision counter and separate cache lifetime so changing steps can reuse pending work.

File import cancellation leaves the displayed batch intact. The file reader checks between files and graphs, and comparison checks during grouping. A synchronous XML load already in progress may finish before the worker exits. The shell checks cancellation again before replacing the batch.

## SQL Server resource resolution

[KeyRecordReader](DeadlockAnalyser.Infrastructure/SqlServer/Resources/KeyRecordReader.cs) reads the
waiter's key hash or heap RID against the original capture before applying a restored database
mapping. It keeps catalog verification and record retrieval on one connection.

- `IndexMetadataReader` checks the captured index and partition, enforces the 100,000 estimated row
  limit and validates filtered index predicates. It combines ordered access keys and clustered locators.
- `KeyLookupQueryBuilder` uses catalog-quoted identifiers and parameterised lock resources. Preview
  and full record reads force the same access path. Heap RIDs use INDEX(0).
- `KeyRecordResultReader` withholds ambiguous results and formats a single current candidate.
  SQL Server's undocumented %%lockres%% can require a scan. A current match cannot prove historical identity.
- `PageReader` verifies the catalog before running DBCC PAGE. `PageOwnership` then checks the returned
  file, page, object, index and partition identifiers before exposing the records.

[ResourceResolutionTests](DeadlockAnalyser.Tests/Resources/ResourceResolutionTests.cs) exercise
failure paths with in-memory readers. The integration suite checks the same paths against live lab data.
