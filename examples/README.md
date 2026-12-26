# Deadlock simulations

Use a local development instance only. The examples deliberately block two sessions to generate a deadlock. Setup creates demo objects once. Use a fresh connection and stop on errors, for example `sqlcmd -S lpc:localhost -E -b -i examples/SplitTriggerDeadlock.sql`. Skip setup if the demo objects already exist.

| Script | Database | Scenario |
| --- | --- | --- |
| [NonUniqueBookmarkLookup.sql](NonUniqueBookmarkLookup.sql) | ISL_Develop_DEV | Two rows share CustomerId = 42. The clustered and nonclustered links should both open OrderId = 1, OrderNo = 101, Amount = 100. |
| [HeapBookmarkLookup.sql](HeapBookmarkLookup.sql) | ISL_Develop_DEV | A nonclustered index seek waits on a heap RID. Both OrderNo = 101 and the RID should open OrderId = 1, Amount = 100. |
| [PartitionedBookmarkLookup.sql](PartitionedBookmarkLookup.sql) | ISL_Develop_DEV | All three partitions contain OrderNo = 101. Both keys should open OrderId = 1, Amount = 100 in partition 2. |
| [FilteredBookmarkLookup.sql](FilteredBookmarkLookup.sql) | ISL_Develop_DEV | A filtered nonclustered index seek and clustered key lookup conflict with an update. Expect OrderNo = 101 and OrderId = 1. The inactive row with OrderId = 2 shares that order number and must be excluded. |
| [NestedDeadlock.sql](NestedDeadlock.sql) | ISL_Develop_DEV | Two procedures wait through View_Amounts → fn_ById → View_TableBC → TableB. |
| [JoinedObjectDeadlocks.sql](JoinedObjectDeadlocks.sql) | ISL_Develop_DEV | Two procedure pairs join TableA to a view or inline TVF over TableB and TableC. Both contend on TableB keys. |
| [KeyDeadlocks.sql](KeyDeadlocks.sql) | ISL_Develop_DEV | Stored procedure and ad hoc key waits, adapted from the Stamp simulations with a separate demo table |
| [PageConversionDemo.sql](PageConversionDemo.sql) | tempdb | IX to S page conversion |
| [PageConversionDev.sql](PageConversionDev.sql) | ISL_Develop_DEV | Same page conversion with persistent demo objects |
| [TriggerDeadlock.sql](TriggerDeadlock.sql) | ISL_Develop_DEV | Both the acquisition and wait occur inside the trigger |
| [SplitTriggerDeadlock.sql](SplitTriggerDeadlock.sql) | ISL_Develop_DEV | The procedure takes X and the trigger requests S |

Follow each script's timing instructions in two new sessions. Expect one session to receive error 1205. A timeout alone does not demonstrate a deadlock. Check the actual lock modes in the system_health event. The demo transactions roll back, leaving the setup objects available for source and key lookup. Objects in tempdb disappear on restart.

[ViewDemoPage.sql](ViewDemoPage.sql) is a guarded diagnostic for the original localhost page capture. It checks the original database, page and object identifiers. For a fresh run, open the page link in the analyser instead.
