using DeadlockAnalyser.Core.Sql;
using DeadlockAnalyser.Core.Models;
using DeadlockAnalyser.Core.Overview;
using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace DeadlockAnalyser.Core.Sources;

public static class ProcedureAddress
{
    public static bool DefinesProcedure(SqlSource source, string schema, string name)
    {
        if (source.Definition == null) return false;
        var script = new TSql170Parser(true).Parse(new StringReader(source.Definition), out var errors);
        if (errors.Count != 0 || script is not TSqlScript sql) return false;
        var procedures = sql.Batches.SelectMany(b => b.Statements).OfType<ProcedureStatementBody>().ToArray();
        if (procedures.Length != 1) return false;
        var id = procedures[0].ProcedureReference.Name;
        return id.BaseIdentifier.Value == name && (id.SchemaIdentifier?.Value ?? "dbo") == schema;
    }

    public static bool Named(Frame frame) =>
        !string.IsNullOrWhiteSpace(frame.Procedure) &&
        !string.Equals(frame.Procedure, "adhoc", StringComparison.OrdinalIgnoreCase) &&
        !string.Equals(frame.Procedure, "unknown", StringComparison.OrdinalIgnoreCase) &&
        SqlObjectNameParser.Parse(frame.Procedure) != null;

    public static (string Database, string Schema, string Name) Address(ProcessDetails worker, Frame frame)
    {
        var id = SqlObjectNameParser.Parse(frame.Procedure);
        var db = id?.Database;
        if (db == null || Guid.TryParse(db, out _)) db = worker.Process.Attributes.GetValueOrDefault("currentdbname");
        return (db ?? "", id?.Schema ?? "dbo", id?.Name ?? "");
    }
}
