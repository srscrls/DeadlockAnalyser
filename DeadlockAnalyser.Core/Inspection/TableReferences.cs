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
}
