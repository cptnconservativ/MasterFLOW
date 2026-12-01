using MasterFlow.Application.Tools;
using MasterFlow.Domain;
using Xunit;

namespace MasterFlow.IntegrationTests;

/// <summary>Clicking a message finds the input line it is about.</summary>
public class InputLocatorTests
{
    private static readonly DesignToolContext Us = new(UnitSystem.USCustomary);

    private static string LineText(string input, int? i) => i is null ? "(none)" : input.Replace("\r", "").Split('\n')[i.Value].Trim();

    [Fact]
    public void UnreadableNumber_PointsAtItsKey()
    {
        var tool = DesignTools.Find("low-pressure-sewer")!;
        var input = tool.SampleInput(Us).Replace("min velocity = 2.5", "min velocity = abc");
        var m = tool.Run(input, Us).Messages.First(x => x.Code == "E-TL-002");
        Assert.StartsWith("min velocity = abc", LineText(input, InputLocator.Line(input, $"{m.Severity} [{m.Code}] {m.Text}")));
    }

    [Fact]
    public void RowLabelMessage_PointsAtTheTableRow()
    {
        var tool = DesignTools.Find("sanitary-network")!;
        var input = tool.SampleInput(Us);
        var m = tool.Run(input, Us).Messages.First(x => x.Code == "W-SS-002");
        string label = m.Text[..m.Text.IndexOf(':')];
        var line = LineText(input, InputLocator.Line(input, $"{m.Severity} [{m.Code}] {m.Text}"));
        Assert.StartsWith(label, line);
    }

    [Fact]
    public void KeyNamedInText_AndSpanOfLine()
    {
        const string input = "flow = 3\r\nmin pump flow = 8\r\n# min pump flow note";
        Assert.Equal(1, InputLocator.Line(input, "Warning [W-X] The min pump flow is below the curve."));
        Assert.Null(InputLocator.Line(input, "Info [I-X] Nothing here matches."));
        var (start, len) = InputLocator.Span(input, 1);
        Assert.Equal("min pump flow = 8", input.Substring(start, len));
    }
}
