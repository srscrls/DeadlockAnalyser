# DeadlockAnalyser

See the [solution guide](Architecture.md) for feature folders, interfaces, SQL queries and dependency injection.

## Resolve against a restored database

In Overview, tick **Use restored database** for the selected deadlock. Select a server (including (localdb)\MSSQLLocalDB), choose **List databases**, select the restored copy and click **Verify and resolve**. The application checks available object, index and HoBT metadata before reading keys and SQL definitions. The amber mapping label shows the original and target database names and IDs. Click it to change the copy or untick the option to return to the original server.

Mapping is scoped to one deadlock in this import, with a separate cache. It requires one identifiable captured resource database. Automatic procedure lookups outside that database are skipped. Captured IDs, wait strings and SQL remain unchanged. The restored database may contain newer or older data. Metadata matches cannot prove backup lineage or historical row identity. Use a trusted native restore close to the event time. Reapply the mapping if you replace the restored database.

## Analysis

Select a cycle to see its pattern, victim, participants, lock modes and exchange references. The first recommendation opens automatically. Compare the supporting evidence with the execution plan and transaction history. A likely lookup is an inference from the access paths and captured SELECT. Analysis does not retrieve plans or execute suggested SQL.

For simple single-table SELECTs, successful key resolution supplies current index coverage. The analyser compares projected columns with the index keys, includes and implicit clustered locator. It can show a proposed index for an isolated test copy without the original index. Filtered, unique and partitioned indexes receive an INCLUDE fragment to preserve the existing definition. Check predicate columns, options, write costs and plans before deployment. Suggested hints are controlled experiments. An illustrative access sequence is not a SQL rewrite.

## Deadlock Walkthrough

For a two-process deadlock without exchange resources, Overview uses **Deadlock Walkthrough** instead of inline stepping. The window opens on the selected cycle, or Cycle 1 from **All workers**. Open it after resource lookups finish. Select a cycle and use **Next**, **Previous** or the step labels. **Show full deadlock** jumps to the outcome, where the victim is identified. For larger deadlocks or any report containing a parallel exchange, use the Overview cycle picker and **Step through** instead.

The report is a snapshot. The walkthrough presents ownership before waits and reconstructs a possible sequence. Green marks likely acquisitions, amber marks requests and purple brackets show transaction or trigger scope. Each pane has its own frame picker. Missing SQL matches are left unhighlighted. The walkthrough uses cached definitions and keys. Underlined resource links query current data, which may differ from the original records.

For a wait through schema-qualified views or inline table-valued functions in the same database, **Show dependency** opens the deepest query. Use the numbered selector to trace the path back to the procedure. The analyser follows up to 32 levels, skips ambiguous paths and labels the result as likely. Automatic discovery uses visible SQL Server metadata and the current definitions.

For offline analysis, load the procedure first if the captured statement is incomplete. In **Load SQL** on frame 1, choose a referenced object, supply its full schema-qualified CREATE or ALTER definition from SQL Server, a file or pasted SQL, then select **Apply SQL**. Reopen **Load SQL** for the next level. Offline references can appear as **Table or view** until a definition is supplied. Overrides apply to this worker in this import. **Remove manual definition** restores automatic lookup when available.

When the acquisition and wait map to different frames, **Both statements** shows the likely acquisition above the waiting statement with their original line numbers. Clear it or select a frame to inspect the full SQL. **Load SQL** defaults to the selected frame. To trace an earlier write through a trigger, load both definitions. The analyser checks the trigger name, table and firing action against the calling statement. The report alone does not prove when a held lock was acquired.

Browse [all deadlock simulations](examples/README.md). See [the procedure and trigger demo](examples/SplitTriggerDeadlock.sql) for an isolated example with an earlier procedure UPDATE and a trigger SELECT.

## Import from SQL Server

Open the solution with the .NET 10 SDK on Windows. Choose **SQL Server** for an on-demand, read-only import of xml_deadlock_report events from the running system_health session.

1. Use the local default instance, or clear the checkbox and enter a server or server\instance. The app uses the current Windows identity. The fixed lpc:localhost option uses local shared memory and trusts the local certificate. Other server names require certificate validation.
2. Choose retained event files for history or the ring buffer for recent events. File import uses the standard system_health_*.xel rollover files in the active target directory, read by SQL Server. Custom sessions, URL targets and continuous polling are outside this version.
3. Select 1–365 days and 1–1000 newest reports. Event times are UTC. The window limits returned reports, but SQL Server may still scan the retained files.
4. Select **Import**. A successful import replaces the current list. Empty results and cancellation preserve it. Repeat the import to refresh.

The Windows login needs access to master, the Extended Events session and target views, and the file reader for file imports. The app does not create sessions, grant access or change SQL Server settings. Missing events may have rolled over or been truncated. Compare counts only within the retained sample.

Overview selects **Cycle 1** when exactly one cycle is found and the search is complete. Choose **All workers** to see every reported worker and resource. This is the default when there are multiple cycles or none.

## Inspect SQL and locks

Select a worker in **Processes**, then choose **Inspect SQL and locks**. Each execution frame and the input buffer can be inspected offline. The inspector includes all reported resources for that worker, even during an isolated walkthrough.

Choose a frame and select **Load SQL** in either the inspector or a walkthrough pane.

- **SQL Server** uses Windows authentication and a parameterized metadata query. Confirm the server, database, schema and database object (T-SQL stored procedure, function, trigger or view), then select **Load definition**.
- **From file** reads a local .sql or .txt file and previews the contents.
- **Paste SQL** accepts a definition or SQL batch. Use **Preview match** to see the highlighted statement.

Review the exact, partial or unverified result before choosing **Apply SQL**. Unverified sources are available for reading without verified lock attribution. The application never executes supplied SQL. **Cancel** discards edits. **Reset to captured SQL** selects the original XML for the frame.

Selections are kept in memory for the current import, separately for each process and frame. Both windows share the selection, and Overview recalculates its SQL badges when you close the window. Manual choices take precedence over automatic lookups and survive **Refresh**. Reimporting clears them. Changing SQL in a walkthrough preserves the current step.

The innermost frame opens first. Expand callers independently or use **Expand all** and **Collapse all**. Select a frame to target its definition controls. A purple bracket in the line-number gutter marks a transaction or trigger body surrounding the matched statement. An open bracket means the end is unknown. The end marker describes the current source code. It cannot establish whether a later COMMIT or ROLLBACK ran.

Operation badges show the SQL associated with each resource. Hover over the SQL preview for the full matched statement. When the active SQL is unknown, a unique matching SELECT in the input buffer is labelled as an inference. A missing badge means the available evidence was insufficient.

Green marks a likely source of a held lock. The inspector looks for a unique earlier statement in the current block or a directly linked EXEC caller with a compatible lock mode and table, stopping at transaction and control-flow boundaries. This cannot prove which key was locked. Orange marks the likely statement requesting the resource. Yellow marks an exact or captured frame without a mapped request. The frame text indicates partial and unverified matches. Expand **Lock details** for SQL, typical modes and additional evidence. Resource highlights use table names and explicit index hints. Names alone cannot resolve aliases, dynamic SQL, implicit index access or the exact key or page. A held lock may originate from earlier work in the transaction.

## Resources and exchanges

The grid shows the table name above its database and schema. A grey Hash badge identifies the captured key hash when available. A blue badge shows the current key candidate once resolved. Ambiguous hashes are omitted.

Click an underlined key lock or page in the Resource column to read the current record or page on the server shown in Overview. The R number matches Overview even when the grid is sorted. The lookup uses Windows authentication. Exchanges and resources without a usable key hash or page address have no record link.

Select a resource to see its owners, waiters and attributes. Click a procedure name or SQL preview above the process ID to inspect the worker without leaving this tab.

## Match a key lock to a current row

The lookup uses the waiter’s KEY resource, database ID and HoBT to select the hash. It checks the current table and index against the capture before using SQL Server’s undocumented %%lockres%% expression. This can scan the index. The lookup forces the captured index, with a 100,000 estimated row limit and a 10-second command timeout. It supports clustered and nonclustered rowstore indexes on tables with a unique or non-unique clustered key. For a partitioned index, the captured HoBT identifies the current partition. Both key and full-record queries use the index partition function and column to restrict matches to that partition. The estimated row limit applies to that partition. See the [partitioned bookmark lookup simulation](examples/PartitionedBookmarkLookup.sql). Nonclustered results list the index keys first, followed by the clustered key columns that identify the row. Shared columns appear once. For a non-unique clustered index, the cards show the captured hash alongside the key values. The clustered key also carries a non-unique label. Both reads use the captured index and hash, so duplicate column values alone never select a record. Ambiguous hash matches remain unresolved. See the [non-unique bookmark lookup simulation](examples/NonUniqueBookmarkLookup.sql).

On heaps, nonclustered keys show the index columns. A RID lock shows file:page:slot when the resource and its waiters agree. Click the RID to read the current row from the verified heap using the same scan limit and timeout. A missing or ambiguous slot falls back to page inspection. Rows can move and slots can be reused, so the current record may differ from the captured one. See the [RID lookup simulation](examples/HeapBookmarkLookup.sql).

For a filtered nonclustered index, the analyser reads the current filter from sys.indexes and regenerates a validated predicate for both key lookup and full-row retrieval. Supported forms include simple column-to-constant comparisons, IS NULL, IS NOT NULL and literal IN lists joined by AND. If the filter is unavailable or unsupported, the lookup is skipped. A row that no longer satisfies the filter will not resolve. See the [filtered bookmark lookup simulation](examples/FilteredBookmarkLookup.sql).

A unique match is a current candidate, not proof of historical contents. Rows, permissions and physical IDs can change. Multiple matches are treated as ambiguous. No captured SQL is executed.

**Auto resolve resources** is checked by default in the Extended Events import window. Selecting a deadlock looks up current key columns and procedure definitions on the source server. Clear the checkbox to skip both background reads for that import. XML imports also skip these reads. For manual key lookup, confirm the SQL Server field in **Overview** and choose **Resolve keys**. Use **Load SQL** in the inspector or walkthrough for individual frames. Switching deadlocks cancels pending lookups. Hover over the status for skipped keys. Full rows are fetched only when you open a resolved key.

The app caches successful lookups in memory for the current import. Key candidates belong to one deadlock and server. Procedure definitions can be shared across deadlocks on the same server when the database, schema and name match. Choose **Refresh** in Overview to clear and reload the selected deadlock’s key values and procedure definitions from the displayed server. Other deadlocks retain their keys and reuse updated definitions for procedures they share. Reimport to refresh the entire batch. Opening a record still checks SQL Server for the current row.

Click an underlined page number on a held or requested card to inspect the current page on the selected server. The app checks database identity and page ownership, runs DBCC PAGE only on demand, and checks the returned header before showing records. The records grid shows physical slot numbers in shaded row headers, separate from the table columns. SQL Server permissions and output formats vary. Physical records may include sensitive or deleted data. Page contents can change, and a page lock alone cannot identify which rows were involved.

Click an underlined key on a held or requested Overview card to open the current record. The app checks the hash and key again and reads all visible columns on demand. The record window shows binary values as hexadecimal. Close it to resume the same walkthrough step.

Open SQL and lock inspection to see the likely acquisition line and lock explanations. Unavailable or unmatched definitions leave captured SQL in use.

Click an underlined procedure in **Overview** to inspect the stack with its procedure frame selected. For ad hoc SQL, open the inspector from **Processes**.
