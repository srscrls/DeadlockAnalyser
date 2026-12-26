# Integration tests

Run from the solution directory on Windows with the .NET 10 SDK. The WPF checks create invisible windows on an STA thread and need a desktop session.

## Default run

~~~powershell
dotnet test -c Release
~~~

The default run includes all 13 saved simulations in [Fixtures/Simulations](Fixtures/Simulations) without SQL Server access. The synthetic XML fixture exercises file import, duplicate handling, cycle detection, lock explanations and walkthrough playback. The WPF checks exercise Overview, cancellation and retry of file imports, SQL inspection and walkthrough windows. Missing local parameters cause NUnit to skip the corresponding external tests. Configured paths that are missing or unreadable fail their tests.

## Local run

Create Integration.local.runsettings at the repository root using the example below. This file is ignored by Git. Use absolute paths and Windows authentication. Only configure the groups you intend to run.

~~~xml
<RunSettings>
  <TestRunParameters>
    <Parameter name="XmlDirectory" value="C:\Deadlocks\Reports" />
    <Parameter name="Server" value="lpc:localhost" />
    <Parameter name="NestedSimulation" value="DLA_NestedLab" />
    <Parameter name="RestoredServer" value="(localdb)\MSSQLLocalDB" />
    <Parameter name="RestoredDatabase" value="RestoredSimulation" />
  </TestRunParameters>
</RunSettings>
~~~

~~~powershell
dotnet test -c Release --settings Integration.local.runsettings
dotnet test DeadlockAnalyser.IntegrationTests -c Release --settings Integration.local.runsettings --filter "TestCategory=LocalDB"
~~~

| Category | Coverage and prerequisites |
|---|---|
| Xml | Synthetic example and any configured XML collections |
| Wpf | Five synthetic desktop checks and two configured live dialog checks |
| LocalXml | Private XML files in the configured reports folder, including duplicates. Keep this folder outside the repository |
| Simulations | All bundled simulation captures, without SQL access |
| SqlServer | Matching live simulation objects and captures, including keys, heap RID, page records, triggers and joins |
| ExtendedEvents | SQL Server system_health event files, up to 100 events over 365 days. Configure NestedSimulation to also require a retained nested simulation using that object-name marker |
| LocalDB | The restore capture and a matching restored database. Validates mapping, keys, full rows, procedure text, rejection of a wrong database ID and cache separation |

### Saved simulations

The [simulation captures](Fixtures/Simulations) are copied to the test output on build. Host and login fields are anonymised. Resource IDs still refer to the original simulation databases. The [example scripts](../examples/README.md) appear under Examples in Visual Studio.

~~~powershell
dotnet test DeadlockAnalyser.IntegrationTests -c Release --filter "TestCategory=Simulations"
~~~

The live checks use the application readers with Windows authentication. They do not start simulations, change data or restore databases. Only point them at trusted lab captures and servers. The login needs access to the relevant metadata, definitions, tables, pages and event files. Key lookups may scan small partitions. The tempdb page example is inspected offline only.

The LocalDB example expects the bookmark lookup simulation for OrderNo 101. The capture must correspond to the backup. Changes to data, indexes, page allocation or event retention can invalidate live checks. Keep private XML files, local settings and detailed test logs outside source control.
