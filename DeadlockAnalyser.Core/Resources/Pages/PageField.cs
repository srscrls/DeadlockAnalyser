using System.Data;
using System.Text.RegularExpressions;

namespace DeadlockAnalyser.Core.Resources.Pages;

public sealed record PageField(string ParentObject, string Object, string Field, string Value)
{
    public bool Header => ParentObject == "PAGE HEADER:" && !Object.StartsWith("Slot ", StringComparison.Ordinal);

    public static DataTable Records(IEnumerable<PageField> fields)
    {
        var table = new DataTable();
        table.Columns.Add("Slot", typeof(int));
        var rows = new SortedDictionary<int, DataRow>();
        foreach (var item in fields)
        {
            var match = Regex.Match(item.ParentObject, @"^Slot (\d+) ");
            if (!match.Success || !int.TryParse(match.Groups[1].Value, out var slot) ||
                !item.Object.StartsWith($"Slot {slot} Column ", StringComparison.Ordinal) ||
                string.IsNullOrWhiteSpace(item.Field)) continue;
            if (!rows.TryGetValue(slot, out var row))
            {
                rows[slot] = row = table.NewRow();
                row[0] = slot;
            }
            string name = item.Field == "Slot" ? "Slot (column)" : item.Field;
            if (!table.Columns.Contains(name)) table.Columns.Add(name);
            row[name] = item.Value;
        }
        foreach (var row in rows.Values) table.Rows.Add(row);
        return table;
    }
}
