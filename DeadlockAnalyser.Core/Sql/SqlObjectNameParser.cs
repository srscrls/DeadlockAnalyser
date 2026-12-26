using System.Text;

namespace DeadlockAnalyser.Core.Sql;

public static class SqlObjectNameParser
{
    // Deadlock XML may contain raw metadata (including spaces and database GUIDs)
    // as well as delimited identifiers. Do not interpret it as an executable SQL batch.
    public static SqlObjectName? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var parts = new List<string>(4);
        int i = 0;
        while (i < text.Length)
        {
            if (parts.Count == 4) return null;
            while (i < text.Length && char.IsWhiteSpace(text[i])) i++;
            if (i == text.Length) return null;
            if (text[i] is '[' or '"')
            {
                char end = text[i++] == '[' ? ']' : '"';
                var part = new StringBuilder();
                while (true)
                {
                    if (i == text.Length) return null;
                    char ch = text[i++];
                    if (ch == end)
                    {
                        if (i == text.Length || text[i] != end) break;
                        i++;
                    }
                    part.Append(ch);
                }
                if (part.Length == 0) return null;
                parts.Add(part.ToString());
                while (i < text.Length && char.IsWhiteSpace(text[i])) i++;
            }
            else
            {
                int start = i;
                while (i < text.Length && text[i] != '.') i++;
                parts.Add(text[start..i].Trim());
            }
            if (i == text.Length) break;
            if (text[i++] != '.' || i == text.Length) return null;
        }
        return FromParts(parts);
    }

    // ScriptDom already decodes delimiters and represents omitted qualifiers as empty parts.
    internal static SqlObjectName? FromParts(IReadOnlyList<string> parts)
    {
        if (parts.Count is < 1 or > 4 || string.IsNullOrEmpty(parts[^1])) return null;
        string? Part(int n) => parts.Count >= n && !string.IsNullOrEmpty(parts[^n]) ? parts[^n] : null;
        return new(Part(3), Part(2), parts[^1], Part(4));
    }
}
