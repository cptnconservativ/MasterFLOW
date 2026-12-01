using MasterFlow.Hydraulics;

namespace MasterFlow.Application.Tools;

/// <summary>
/// Catches input a tool never read: a misspelled key ("slop = 0.02") or section ("[Reachs]") would otherwise be
/// ignored and the tool would run on its default without a word. A run is wrapped in <see cref="Run"/>; every
/// <see cref="ToolInput"/> parsed from the user's text is watched, and keys and sections no parse read come back as
/// warnings W-TL-010 / W-TL-011, with the closest key the tool did read (or the sample uses) as a suggestion.
/// Input parsed from other text (the report builder re-running other tools) is not checked.
/// </summary>
public static class InputUsage
{
    /// <summary>Runs <paramref name="run"/> and adds a warning for every key or section of <paramref name="input"/> the tool did not read.</summary>
    public static ToolResult Run(IDesignTool tool, string input, DesignToolContext context, Func<ToolResult> run)
    {
        var parsed = new List<ToolInput>();
        ToolResult result;
        using (ToolInput.Track(parsed)) result = run();
        List<ToolInput> all;
        lock (parsed) all = [.. parsed];
        // Check only what was parsed from the user's text; reads by any parse (a tool may hand reworked text to a helper) count as used.
        var mine = all.Where(p => p.Source == (input ?? "")).ToList();
        if (mine.Count == 0) return result;
        // A run that stopped on an error never read its later keys, so only likely typos (with a suggestion) are reported then.
        var warnings = Unused(mine, () => SampleKeys(tool, context), all, typosOnly: !result.Succeeded);
        return warnings.Count == 0 ? result : result with { Messages = [.. result.Messages, .. warnings] };
    }

    /// <summary>Warnings for keys and sections that none of <paramref name="inputs"/> (all parsed from the same text) read.</summary>
    public static List<CalcMessage> Unused(IReadOnlyList<ToolInput> inputs, Func<(HashSet<string> Keys, HashSet<string> Sections)> sample,
        IReadOnlyList<ToolInput>? alsoRead = null, bool typosOnly = false)
    {
        var first = inputs[0];
        var readers = (alsoRead ?? inputs).Concat(inputs).Distinct().ToList();
        var read = new HashSet<string>(readers.SelectMany(i => i.ReadKeys), StringComparer.OrdinalIgnoreCase);
        var msgs = new List<CalcMessage>();
        (HashSet<string> Keys, HashSet<string> Sections)? known = null;
        foreach (var key in first.Keys)
        {
            if (read.Contains(key)) continue;
            known ??= sample();
            if (known.Value.Keys.Contains(key)) continue;   // a real key this run had no use for (e.g. an option for another method)
            string? hint = Closest(key, read.Where(k => first.Keys.Contains(k) is false).Concat(known.Value.Keys));
            if (typosOnly && hint is null) continue;
            msgs.Add(CalcMessage.Warning("W-TL-010", $"{Describe(key)} is not an input this tool used, so it was ignored and the default applies{(hint is null ? "" : $" (did you mean {Describe(hint)}?)")}. Check the spelling."));
        }
        foreach (var section in first.SectionNames)
        {
            if (readers.Any(i => i.SectionWasRead(section)) || read.Any(k => k.StartsWith(section + ".", StringComparison.OrdinalIgnoreCase))) continue;
            known ??= sample();
            if (known.Value.Sections.Contains(section)) continue;
            string? hint = Closest(section, known.Value.Sections);
            if (typosOnly && hint is null) continue;
            msgs.Add(CalcMessage.Warning("W-TL-011", $"Section [{section}] is not one this tool reads, so its lines were ignored{(hint is null ? "" : $" (did you mean [{hint}]?)")}. Check the heading."));
        }
        return msgs;
    }

    private static (HashSet<string>, HashSet<string>) SampleKeys(IDesignTool tool, DesignToolContext context)
    {
        try
        {
            var s = ToolInput.Parse(tool.SampleInput(context));
            return (new HashSet<string>(s.Keys, StringComparer.OrdinalIgnoreCase), new HashSet<string>(s.SectionNames, StringComparer.OrdinalIgnoreCase));
        }
        catch { return ([], []); }
    }

    /// <summary>"slope", or "area" under [BMP 1] for a key inside a section.</summary>
    private static string Describe(string key)
    {
        int dot = key.IndexOf('.');
        return dot <= 0 ? $"\"{key}\"" : $"\"{key[(dot + 1)..]}\" under [{key[..dot]}]";
    }

    /// <summary>The candidate nearest <paramref name="word"/> by edit distance, when it is close enough to be a typo.</summary>
    public static string? Closest(string word, IEnumerable<string> candidates)
    {
        string? best = null; int bestD = int.MaxValue;
        foreach (var c in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            int d = Distance(word.ToLowerInvariant(), c.ToLowerInvariant());
            if (d < bestD) { bestD = d; best = c; }
        }
        return best is not null && bestD > 0 && bestD <= Math.Max(2, word.Length / 4) ? best : null;
    }

    private static int Distance(string a, string b)
    {
        var prev = new int[b.Length + 1];
        var cur = new int[b.Length + 1];
        for (int j = 0; j <= b.Length; j++) prev[j] = j;
        for (int i = 1; i <= a.Length; i++)
        {
            cur[0] = i;
            for (int j = 1; j <= b.Length; j++)
                cur[j] = Math.Min(Math.Min(cur[j - 1] + 1, prev[j] + 1), prev[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            (prev, cur) = (cur, prev);
        }
        return prev[b.Length];
    }
}
