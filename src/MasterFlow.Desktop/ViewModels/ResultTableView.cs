using MasterFlow.Application.Tools;

namespace MasterFlow.Desktop.ViewModels;

/// <summary>A cell of a result grid: its text, column width, alignment (numbers right) and whether it is a status word.</summary>
public sealed record ResultCell(string Text, double Width, bool IsNumber, bool IsStatus);

/// <summary>A row of a result grid; <see cref="Fails"/> paints it red and <see cref="Warns"/> amber.</summary>
public sealed record ResultRow(IReadOnlyList<ResultCell> Cells, bool Fails, bool Warns);

/// <summary>One tool result table laid out as a grid for the Design tools window.</summary>
public sealed record ResultTableView(string Title, IReadOnlyList<ResultCell> Header, IReadOnlyList<ResultRow> Rows, string Notes)
{
    public bool HasNotes => Notes.Length > 0;

    /// <summary>Status words that mark a row as failing; the tools write these in a check column.</summary>
    private static readonly string[] FailWords = ["FAILS", "FAIL", "EXCEEDS", "TOO SMALL", "TOO FAST", "TOO CLOSE", "OVER", "NOT OK"];
    /// <summary>Status words that ask for a look but do not fail.</summary>
    private static readonly string[] WarnWords = ["CHECK", "LOW", "HIGH"];

    public static bool IsFailWord(string s) => FailWords.Any(w => s.Equals(w, StringComparison.Ordinal) || s.StartsWith(w + " ", StringComparison.Ordinal) || s.StartsWith(w + ":", StringComparison.Ordinal));
    public static bool IsWarnWord(string s) => WarnWords.Any(w => s.Equals(w, StringComparison.Ordinal) || s.StartsWith(w + " ", StringComparison.Ordinal));

    public static ResultTableView From(ToolTable t)
    {
        var text = t.Rows.Select(r => r.Select(DesignTools.Cell).ToList()).ToList();
        int cols = Math.Max(t.Headers.Count, text.Select(r => r.Count).DefaultIfEmpty(0).Max());
        var widths = Enumerable.Range(0, cols).Select(i =>
            Math.Clamp(7.5 * Math.Max(Math.Min(i < t.Headers.Count ? t.Headers[i].Length : 0, 18), text.Select(r => i < r.Count ? r[i].Length : 0).DefaultIfEmpty(0).Max()) + 14, 48, 320)).ToList();
        // A column of numbers has its heading right-aligned over them.
        var numeric = Enumerable.Range(0, cols).Select(i => t.Rows.Count(r => i < r.Count && r[i] is double or int or float or decimal) * 2 > t.Rows.Count(r => i < r.Count && r[i] is not null)).ToList();
        var header = Enumerable.Range(0, cols).Select(i => new ResultCell(i < t.Headers.Count ? t.Headers[i] : "", widths[i], numeric[i], false)).ToList();
        var rows = t.Rows.Select((r, k) =>
        {
            var cells = Enumerable.Range(0, cols).Select(i =>
            {
                object? v = i < r.Count ? r[i] : null;
                string s = i < text[k].Count ? text[k][i] : "";
                bool status = v is string str && (IsFailWord(str.Trim()) || IsWarnWord(str.Trim()) || str.Trim() is "OK" or "PASS" or "SIZED");
                return new ResultCell(s, widths[i], v is double or int or float or decimal, status);
            }).ToList();
            var words = r.OfType<string>().Select(x => x.Trim()).ToList();
            return new ResultRow(cells, words.Any(IsFailWord), words.Any(IsWarnWord));
        }).ToList();
        return new ResultTableView(t.Title, header, rows, string.Join("\n", t.Notes ?? []));
    }
}
