using System.Data.Common;
using DeadlockAnalyser.Core.Inspection;
using DeadlockAnalyser.Core.Interfaces;
using DeadlockAnalyser.Core.Models;
using DeadlockAnalyser.Core.Overview;
using DeadlockAnalyser.Core.Resources;
using DeadlockAnalyser.Core.Sources;

namespace DeadlockAnalyser.ViewModels.Sources;

public sealed class SqlSourceViewModel
{
    private readonly ISqlDefinitionReader definitions;
    private readonly ISqlFileReader files;
    private readonly DatabaseMapping? mapping;
    private readonly Frame frame;
    private readonly LockEntry[] locks;
    private readonly SqlObjectAddress original;
    private readonly Dictionary<SqlSourceType, SqlSource> drafts = [];
    private CancellationTokenSource? operation;

    public string Context { get; }
    public IReadOnlyList<SqlSourceTarget> Targets { get; }
    public SqlDependency? Target { get; private set; }
    public SqlSourceType Tab { get; private set; }
    public SqlObjectAddress Address { get; private set; }
    public string FileLabel { get; private set; } = "";
    public string PasteText => drafts.GetValueOrDefault(SqlSourceType.Paste)?.Definition ?? "";
    public SqlSourceValidation Validation { get; private set; } = new("");
    public event Action? Changed;

    public SqlSourceViewModel(ISqlDefinitionReader definitions, ISqlFileReader files, LockRow row, string server, int index, SqlSource current,
        IReadOnlyDictionary<SqlDependency, (int Depth, SqlSource? Source)>? options = null, DatabaseMapping? mapping = null)
    {
        this.definitions = definitions;
        this.files = files;
        this.mapping = mapping;
        frame = FrameSources.Frames(row.Worker)[index];
        locks = [.. row.Held, .. row.Requested];
        var label = FrameSources.Name(row.Worker, index);
        Context = $"{row.Session}   /   Frame {index + 1}   /   {label}";
        var (db, schema, name) = ProcedureAddress.Address(row.Worker, frame);
        Address = original = new(server, db, schema, ProcedureAddress.Named(frame) ? name : "");
        var targets = new List<SqlSourceTarget> { new($"Frame {index + 1} · {label}", null, current) };
        if (options != null)
        {
            foreach (var (obj, item) in options)
            {
                var kind = item.Source?.Definition == null && !obj.Function ? "Table or view" : obj.Kind;
                var indent = new string(' ', item.Depth * 3);
                targets.Add(new($"{indent}↳ {kind} · {obj.FullName}   ({item.Source?.Kind ?? "unresolved"})", obj, item.Source));
            }
        }
        Targets = targets;
        SelectTarget(targets[0]);
    }

    public void SelectTarget(SqlSourceTarget item)
    {
        Cancel();
        drafts.Clear();
        Target = item.Dependency;
        var db = Target?.Database ?? original.Database;
        var restore = mapping?.Matches(db) == true ? mapping : null;
        Address = item.Source?.Address ?? new(restore?.Server ?? original.Server, restore?.Target ?? db,
            Target?.Schema ?? original.Schema, Target?.Name ?? original.Name, restore?.TargetId);
        FileLabel = item.Source?.FileName ?? "Choose a .sql or .txt file";
        Tab = item.Source?.Type is SqlSourceType.File or SqlSourceType.Paste ? item.Source.Type : SqlSourceType.SqlServer;
        if (item.Source is { Type: SqlSourceType.File or SqlSourceType.Paste } source)
            drafts[Tab] = source;
        Publish(new(""));
    }

    public Task SwitchAsync(SqlSourceType tab)
    {
        Tab = tab;
        return ValidateAsync();
    }

    public Task PasteAsync(string text)
    {
        drafts[SqlSourceType.Paste] = SqlSource.Paste(text);
        return ValidateAsync();
    }

    public Task EditAsync(string server, string database, string schema, string name)
    {
        var mapped = mapping != null && mapping.Server.Equals(server.Trim(), StringComparison.OrdinalIgnoreCase)
            && mapping.Target.Equals(database.Trim(), StringComparison.OrdinalIgnoreCase);
        Address = new(server.Trim(), database.Trim(), schema.Trim(), name.Trim(), mapped ? mapping!.TargetId : null);
        drafts.Remove(SqlSourceType.SqlServer);
        return ValidateAsync();
    }

    public Task FetchAsync()
    {
        var a = Address;
        return ValidateAsync(async token => SqlSource.FromServer(a,
            await definitions.ReadAsync(a.Server, a.Database, a.Schema, a.Name, token, a.ExpectedDatabaseId)));
    }

    public Task LoadFileAsync(string path)
    {
        FileLabel = path;
        return ValidateAsync(async token => SqlSource.FromFile(Path.GetFileName(path), await files.ReadAsync(path, token)));
    }

    public void Cancel() => operation?.Cancel();

    private void Publish(SqlSourceValidation result)
    {
        Validation = result;
        Changed?.Invoke();
    }

    public Task RefreshAsync() => ValidateAsync();

    private async Task ValidateAsync(Func<CancellationToken, Task<SqlSource>>? read = null)
    {
        var tab = Tab;
        Cancel();
        using var pending = new CancellationTokenSource();
        operation = pending;
        var token = pending.Token;
        try
        {
            if (read != null)
            {
                drafts.Remove(tab);
                Publish(new("Reading SQL source…"));
                var result = await read(token);
                if (token.IsCancellationRequested) return;
                drafts[tab] = result;
            }
            var source = drafts.GetValueOrDefault(tab);
            if (string.IsNullOrWhiteSpace(source?.Definition))
            {
                Publish(new(tab switch { SqlSourceType.SqlServer => "Check the connection fields and load a definition.",
                    SqlSourceType.File => "Choose a non-empty SQL or text file.", _ => Target == null ? "Paste SQL to check it against the captured statement." : $"Paste the full definition of {Target.FullName}." }));
                return;
            }
            var target = Target;
            Publish(new(target == null ? "Matching the captured statement…" : "Checking dependency definition…"));
            if (tab == SqlSourceType.Paste) await Task.Delay(300, token);
            var sql = await Task.Run(() => target?.Preview(source.Definition) ?? SqlInspection.Create(frame, source.Definition, locks), token);
            if (token.IsCancellationRequested) return;
            Publish(SqlSourceValidation.Matched(source, sql));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) when (ex is DbException or IOException or UnauthorizedAccessException
            or ArgumentException or InvalidOperationException or TimeoutException)
        {
            if (!token.IsCancellationRequested) Publish(new(ex.Message, Failed: true));
        }
        finally { if (operation == pending) operation = null; }
    }

}
