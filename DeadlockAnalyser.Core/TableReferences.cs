using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace DeadlockAnalyser.Core;

internal sealed class TableReferences : TSqlFragmentVisitor
{
    public Dictionary<int, int> StatementEnds { get; } = [];

    public override void Visit(TSqlStatement node)
    {
        StatementEnds[node.StartOffset] = node.StartOffset + node.FragmentLength;
    }

    public List<StatementList> Blocks { get; } = [];
    public override void Visit(StatementList node) => Blocks.Add(node);

    public List<SchemaObjectName> Tables { get; } = [];
    public override void ExplicitVisit(NamedTableReference node)
    {
        if (node.SchemaObject != null) Tables.Add(node.SchemaObject);
        base.ExplicitVisit(node);
    }
}
