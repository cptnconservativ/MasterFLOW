namespace MasterFlow.Application.Tools;

/// <summary>One input a tool's sample uses: a key (with its sample value and comment) or a table section (with its columns).</summary>
public sealed record ToolParameter(string Section, string Key, string SampleValue, string Note, bool IsTable)
{
    /// <summary>The key as a tool reads it: "key", or "Section.key" inside a section.</summary>
    public string FullKey => Section.Length == 0 ? Key : Section + "." + Key;
    /// <summary>How the input names it: "slope", "[BMP 1] area" or "[Reaches] (table)".</summary>
    public string Display => IsTable ? $"[{Section}] table" : Section.Length == 0 ? Key : $"[{Section}] {Key}";
}

/// <summary>
/// The inputs a tool knows, read from its sample (the samples are the tools' documented input: every key with its
/// unit and source in a trailing comment). Used for the Parameters list beside the input and to add the keys an
/// input leaves out, commented out so nothing from the example runs until the engineer sets it.
/// </summary>
public static class ParameterReference
{
    public static IReadOnlyList<ToolParameter> FromSample(string sample)
    {
        var list = new List<ToolParameter>();
        string section = "";
        bool expectHeader = false;
        foreach (var raw in (sample ?? "").Replace("\r", "").Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            if (line.StartsWith('[') && line.EndsWith(']')) { section = line[1..^1].Trim(); expectHeader = true; continue; }
            int eq = line.IndexOf('=');
            if (eq > 0 && !line.Contains('\t') && (section == "" || !line[..eq].Contains(',')))
            {
                string value = line[(eq + 1)..];
                int hash = value.IndexOf(" #", StringComparison.Ordinal);
                list.Add(new ToolParameter(section, line[..eq].Trim(), (hash >= 0 ? value[..hash] : value).Trim(), hash >= 0 ? value[(hash + 2)..].Trim() : "", false));
                continue;
            }
            if (expectHeader && section.Length > 0)
            {
                var cols = (line.Contains('\t') ? raw.Split('\t') : line.Split(',')).Select(c => c.Trim()).Where(c => c.Length > 0);
                list.Add(new ToolParameter(section, "", "", "Columns: " + string.Join(", ", cols), true));
                expectHeader = false;
            }
        }
        return list;
    }

    /// <summary>Sample keys that <paramref name="input"/> does not set (tables are not counted).</summary>
    public static IReadOnlyList<ToolParameter> Missing(string input, string sample)
    {
        var have = ToolInput.Parse(input);
        return FromSample(sample).Where(p => !p.IsTable && !have.Has(p.FullKey)).ToList();
    }

    /// <summary>
    /// <paramref name="input"/> with the missing top-level keys appended as commented-out lines (sample value and note),
    /// so the engineer sees every option without any example value running. Keys inside sections are listed in the comment block too.
    /// </summary>
    public static string AddMissingAsComments(string input, string sample)
    {
        // Keys already listed as comments (an earlier "add missing") are not added twice.
        var commented = new HashSet<string>((input ?? "").Replace("\r", "").Split('\n').Select(l => l.Trim()).Where(l => l.StartsWith('#') && l.Contains('='))
            .Select(l => l.TrimStart('#').Trim()).Select(l => l[..l.IndexOf('=')].Trim()), StringComparer.OrdinalIgnoreCase);
        var missing = Missing(input ?? "", sample).Where(p => !commented.Contains((p.Section.Length > 0 ? $"[{p.Section}] " : "") + p.Key)).ToList();
        if (missing.Count == 0) return input ?? "";
        var lines = new List<string> { "", "# Other inputs this tool reads (from the sample). Remove the leading # and set a value to use one:" };
        foreach (var p in missing)
            lines.Add($"# {(p.Section.Length > 0 ? $"[{p.Section}] " : "")}{p.Key} = {p.SampleValue}{(p.Note.Length > 0 ? "    # " + p.Note : "")}");
        // Top-level keys must come before the first [Section], so put the block there when the input has sections.
        var text = (input ?? "").Replace("\r", "").TrimEnd('\n');
        var all = text.Split('\n').ToList();
        int first = all.FindIndex(l => l.Trim().StartsWith('[') && l.Trim().EndsWith(']'));
        if (first < 0) return text + "\n" + string.Join("\n", lines) + "\n";
        all.InsertRange(first, lines.Skip(1).Append(""));
        return string.Join("\n", all) + "\n";
    }
}
