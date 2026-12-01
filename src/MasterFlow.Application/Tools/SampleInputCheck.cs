using MasterFlow.Hydraulics;

namespace MasterFlow.Application.Tools;

/// <summary>
/// Flags a run made on a tool's worked example, unchanged. The Design tools window opens a tool on its sample, so
/// without this an example's structure names, elevations and flows could run, look like project results and go
/// into a submittal report. The warning travels with the result into every report.
/// </summary>
public static class SampleInputCheck
{
    public const string Code = "W-TL-012";

    /// <summary>True when <paramref name="input"/> is the sample, ignoring line endings, blank lines, trailing spaces and whole-line # comments.</summary>
    public static bool IsSample(string input, string sample) => Normalize(input) == Normalize(sample);

    /// <summary>Adds the warning and a first summary line to <paramref name="result"/> when the input is the unchanged sample.</summary>
    public static ToolResult Mark(ToolResult result, string input, string sample)
    {
        if (!IsSample(input, sample)) return result;
        return result with
        {
            Summary = ["WORKED EXAMPLE INPUT: these results are for the tool's sample data, not project data.", .. result.Summary],
            Messages = [.. result.Messages, CalcMessage.Warning(Code, "This run used the tool's worked example input unchanged. Replace the sample values with project data before relying on the result or issuing the report.")],
        };
    }

    private static string Normalize(string s) =>
        string.Join("\n", (s ?? "").Replace("\r", "").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith('#'))).Trim();
}
