namespace DeadlockAnalyser.Core.Sources;

public sealed record SqlSource
{
    public SqlSourceType Type { get; }
    public string? Definition { get; }
    public SqlObjectAddress? Address { get; }
    public string? FileName { get; }

    private SqlSource(SqlSourceType type, string? definition, SqlObjectAddress? address = null, string? fileName = null)
    {
        Type = type;
        Definition = definition;
        Address = address;
        FileName = fileName;
    }

    // An explicit capture overrides any later automatic definition for this frame.
    public static SqlSource Captured { get; } = new(SqlSourceType.Captured, null);
    public static SqlSource FromServer(SqlObjectAddress address, string? text) => new(SqlSourceType.SqlServer, text, address);
    public static SqlSource Table(SqlObjectAddress address) => new(SqlSourceType.Table, null, address);
    public static SqlSource FromFile(string fileName, string text) => new(SqlSourceType.File, text, fileName: fileName);
    public static SqlSource Paste(string text) => new(SqlSourceType.Paste, text);

    public string Kind => Type switch
    {
        SqlSourceType.SqlServer => "SQL Server",
        SqlSourceType.Table => "Table",
        SqlSourceType.File => "From file",
        SqlSourceType.Paste => "Pasted SQL",
        _ => "Captured SQL"
    };

    public string Detail => Address?.DisplayName ?? FileName ??
        (Type == SqlSourceType.Paste ? "Local text" : "Deadlock XML");
}
