using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace DeadlockAnalyser.Core.Resources.Keys;

public static class IndexFilter
{
    // Only accept simple predicates returned by sys.indexes.filter_definition.
    // Regenerate the validated expression. Never splice metadata text into the query.
    public static string? Predicate(string? definition)
    {
        if (string.IsNullOrWhiteSpace(definition)) return null;
        var text = definition.Trim();
        var parser = new TSql170Parser(true);
        var expression = parser.ParseBooleanExpression(new StringReader(text), out var errors);
        if (errors.Count != 0 || expression == null || expression.StartOffset != 0 ||
            expression.FragmentLength != text.Length || !Supported(expression)) return null;

        new Sql170ScriptGenerator().GenerateScript(expression, out var sql);
        return sql;
    }

    private static bool Supported(BooleanExpression expression) => expression switch
    {
        BooleanParenthesisExpression p => Supported(p.Expression),
        BooleanBinaryExpression { BinaryExpressionType: BooleanBinaryExpressionType.And } andExpression =>
            Supported(andExpression.FirstExpression) && Supported(andExpression.SecondExpression),
        BooleanIsNullExpression test => Column(test.Expression),
        BooleanComparisonExpression c => Column(c.FirstExpression) && Constant(c.SecondExpression) &&
            c.ComparisonType is BooleanComparisonType.Equals or BooleanComparisonType.NotEqualToBrackets
                or BooleanComparisonType.NotEqualToExclamation or BooleanComparisonType.GreaterThan
                or BooleanComparisonType.LessThan or BooleanComparisonType.GreaterThanOrEqualTo
                or BooleanComparisonType.LessThanOrEqualTo,
        InPredicate { NotDefined: false, Subquery: null } list =>
            Column(list.Expression) && list.Values.Count > 0 && list.Values.All(Constant),
        _ => false
    };

    private static bool Column(ScalarExpression value) => value is ColumnReferenceExpression
        { ColumnType: ColumnType.Regular, MultiPartIdentifier.Identifiers.Count: 1, Collation: null };

    private static bool Constant(ScalarExpression value) => value switch
    {
        PrimaryExpression { Collation: not null } => false,
        ParenthesisExpression p => Constant(p.Expression),
        UnaryExpression { UnaryExpressionType: UnaryExpressionType.Negative or UnaryExpressionType.Positive } u =>
            u.Expression is IntegerLiteral or NumericLiteral or RealLiteral,
        StringLiteral or IntegerLiteral or NumericLiteral or RealLiteral or BinaryLiteral or MoneyLiteral => true,
        _ => false
    };
}
