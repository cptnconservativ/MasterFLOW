using System.Text.RegularExpressions;

namespace MasterFlow.Application.Tools;

/// <summary>
/// Finds the input line a message is about, so clicking a message can select that line. Tries, in order: a quoted
/// piece of the message that appears in the input ("min velocty", "abc"), a "key = " the message names, and a row
/// label the message starts with ("S-1: …", "Structure \"MH-2\"") at the start of a table row.
/// </summary>
public static partial class InputLocator
{
    /// <summary>Zero-based line index in <paramref name="input"/>, or null when nothing in the message matches a line.</summary>
    public static int? Line(string input, string message)
    {
        var lines = (input ?? "").Replace("\r", "").Split('\n');
        bool IsData(string l) => l.Trim().Length > 0 && !l.TrimStart().StartsWith('#');

        // 1. Quoted text: the exact value, key or line the message quotes.
        foreach (Match m in Quoted().Matches(message ?? ""))
        {
            string q = m.Groups[1].Value.Trim();
            if (q.Length == 0) continue;
            int? hit = Find(lines, l => IsData(l) && (KeyOf(l)?.Equals(q, StringComparison.OrdinalIgnoreCase) == true || FirstCell(l).Equals(q, StringComparison.OrdinalIgnoreCase)))
                    ?? Find(lines, l => IsData(l) && l.Contains(q, StringComparison.OrdinalIgnoreCase));
            if (hit is not null) return hit;
        }
        // 2. A row label at the start of the message: "S-1: …", "A-2 …".
        var lead = Lead().Match(message ?? "");
        if (lead.Success)
        {
            string label = lead.Groups[1].Value;
            int? hit = Find(lines, l => IsData(l) && FirstCell(l).Equals(label, StringComparison.OrdinalIgnoreCase));
            if (hit is not null) return hit;
        }
        // 3. A key named anywhere in the message, longest first ("min pump flow" before "flow").
        var keys = lines.Select((l, i) => (Key: IsData(l) ? KeyOf(l) : null, i)).Where(x => x.Key is { Length: >= 3 }).OrderByDescending(x => x.Key!.Length);
        foreach (var (key, i) in keys)
            if (Regex.IsMatch(message ?? "", $@"(?<![\w-]){Regex.Escape(key!)}(?![\w-])", RegexOptions.IgnoreCase)) return i;
        return null;
    }

    /// <summary>Character offset and length of line <paramref name="line"/> in <paramref name="input"/> (as typed, with any \r).</summary>
    public static (int Start, int Length) Span(string input, int line)
    {
        int start = 0;
        for (int i = 0; i < line; i++) { int nl = input.IndexOf('\n', start); if (nl < 0) return (input.Length, 0); start = nl + 1; }
        int end = input.IndexOf('\n', start);
        if (end < 0) end = input.Length;
        if (end > start && input[end - 1] == '\r') end--;
        return (start, end - start);
    }

    private static int? Find(string[] lines, Func<string, bool> pred) { for (int i = 0; i < lines.Length; i++) if (pred(lines[i])) return i; return null; }

    private static string? KeyOf(string line)
    {
        int eq = line.IndexOf('=');
        return eq > 0 && !line.Contains('\t') ? line[..eq].Trim() : null;
    }

    private static string FirstCell(string line) => (line.Contains('\t') ? line.Split('\t')[0] : line.Split(',')[0]).Trim();

    [GeneratedRegex("[\"“]([^\"”]{1,80})[\"”]")]
    private static partial Regex Quoted();

    [GeneratedRegex(@"^(?:\w+\s+\[[^\]]+\]\s+)?([A-Za-z0-9][\w.\-]{0,30})\s*:")]
    private static partial Regex Lead();
}
