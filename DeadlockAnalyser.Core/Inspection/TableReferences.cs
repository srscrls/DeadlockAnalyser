using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace DeadlockAnalyser.Core.Inspection;

internal sealed class TableReferences : TSqlFragmentVisitor
{
    public List<TSqlStatement> Statements { get; } = [];
    public Dictionary<int, int> StatementEnds { get; } = [];

    public override void Visit(TSqlStatement node)
    {
        Statements.Add(node);
        StatementEnds[node.StartOffset] = node.StartOffset + node.FragmentLength;
    }

    public List<IList<TSqlStatement>> Blocks { get; } = [];
    public override void Visit(TSqlBatch node) => Blocks.Add(node.Statements);
    public override void Visit(StatementList node) => Blocks.Add(node.Statements);

    public List<NamedTableReference> Named { get; } = [];
    public List<SchemaObjectName> Tables { get; } = [];
    public override void ExplicitVisit(NamedTableReference node)
    {
        if (node.SchemaObject != null) { Tables.Add(node.SchemaObject); Named.Add(node); }
        base.ExplicitVisit(node);
    }

    internal static bool IsStraightLine(TSqlStatement s) =>
        s is UpdateStatement or InsertStatement or DeleteStatement or MergeStatement
            or SelectStatement or WaitForStatement or SetVariableStatement or DeclareVariableStatement or PredicateSetStatement
        || s is CreateTableStatement create && LocalTemp(create.SchemaObjectName)
        || s is DropTableStatement drop && drop.Objects.All(LocalTemp);

    private static bool LocalTemp(SchemaObjectName name) =>
        name.Identifiers.Count == 1 && name.BaseIdentifier.Value is ['#', not '#', ..];
}
