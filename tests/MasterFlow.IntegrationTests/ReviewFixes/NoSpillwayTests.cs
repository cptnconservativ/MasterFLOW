using MasterFlow.Application.Tools;
using MasterFlow.Domain;
using MasterFlow.Hydraulics;

namespace MasterFlow.IntegrationTests.ReviewFixes;

/// <summary>
/// An emergency spillway is optional (Kyle, 2026-12-01): a pond with no spillway must not be failed or warned for
/// lacking one. Spillway checks run only when a spillway is modeled; freeboard is then 1 ft above the routed 100-yr WSE.
/// </summary>
public class NoSpillwayTests
{
    private static readonly DesignToolContext Us = new(UnitSystem.USCustomary);

    private static bool MentionsSpillway(string s) => s.Contains("spillway", StringComparison.OrdinalIgnoreCase);

    [Fact]
    public void Detention_WithoutSpillway_HasNoSpillwayChecksOrMessages()
    {
        var tool = new DetentionTool();
        string input = tool.SampleInput(DesignToolTests.Ctx());
        Assert.Contains("Emergency spillway\tspillway", input);
        input = string.Join("\n", input.Split('\n').Where(l => !l.StartsWith("Emergency spillway\tspillway")));

        var r = tool.Run(input, DesignToolTests.Ctx());
        Assert.True(r.Succeeded, string.Join("\n", r.Messages));
        var checks = r.Tables[1].Rows;
        Assert.DoesNotContain(checks, x => MentionsSpillway((string)x[0]!) || MentionsSpillway((string)x[1]!));
        Assert.DoesNotContain(r.Messages, m => MentionsSpillway(m.Text) && m.Severity != MessageSeverity.Info);
        Assert.DoesNotContain(r.Messages, m => m.Code is "I-DT-005" or "I-DT-012" or "I-DT-006");

        var fb = checks.Single(x => (string)x[0]! == "Freeboard");
        double wse100 = (double)r.Tables[0].Rows.Single(x => (string)x[0]! == "100-yr")[4]!;
        Assert.Equal(107.0 - wse100, (double)fb[2]!, 2);
        Assert.Equal("OK", fb[3]);
    }

    [Fact]
    public void OutletDesigner_WithoutSpillway_HasNoSpillwayRowOrFailure()
    {
        var tool = new OutletDesignerTool();
        string input = tool.SampleInput(Us);
        int at = input.IndexOf("[Spillway]", StringComparison.Ordinal);
        Assert.True(at > 0);
        input = input[..at];

        var r = tool.Run(input, Us);
        Assert.True(r.Succeeded, string.Join("\n", r.Messages.Select(m => m.Text)));
        var checks = r.Tables.Single(t => t.Title == "Criteria checks").Rows;
        Assert.DoesNotContain(checks, x => MentionsSpillway((string)x[0]!));
        Assert.DoesNotContain(r.Messages, m => MentionsSpillway(m.Text) && m.Severity != MessageSeverity.Info);
        Assert.IsType<double>(checks.Single(x => (string)x[0]! == "Freeboard, 100-yr")[2]);
    }
}
