using System.Globalization;
using MasterFlow.Application;
using MasterFlow.Application.Tools;
using MasterFlow.Domain;

namespace MasterFlow.IntegrationTests;

/// <summary>"." is the only decimal separator in MasterFlow input, whatever the PC's region setting (Kyle, 2026-11-30).</summary>
public class DecimalPointTests
{
    private static void InCommaCulture(Action test)
    {
        var prev = CultureInfo.CurrentCulture;
        try
        {
            var comma = (CultureInfo)CultureInfo.InvariantCulture.Clone();
            comma.NumberFormat.NumberDecimalSeparator = ",";
            comma.NumberFormat.NumberGroupSeparator = ".";
            CultureInfo.CurrentCulture = comma;
            test();
        }
        finally { CultureInfo.CurrentCulture = prev; }
    }

    [Fact]
    public void ToolInput_ReadsPointDecimals_AndNeverCommaDecimals() => InCommaCulture(() =>
    {
        Assert.True(ToolInput.TryNumber("1.5", out double v));
        Assert.Equal(1.5, v);
        // "1,5" is not one and a half: with "." the decimal point a comma can only group thousands.
        Assert.True(!ToolInput.TryNumber("1,5", out v) || v != 1.5);
    });

    [Fact]
    public void StationPoints_CommaAlwaysSeparatesValues() => InCommaCulture(() =>
    {
        var r = StationPointText.Parse("0,5\n10,4.25");
        Assert.Empty(r.Errors);
        Assert.Equal(10, r.Points[1].Station);
        Assert.Equal(4.25, r.Points[1].Elevation);
        Assert.Equal("10\t4.25", StationPointText.Format([r.Points[1]]));
    });
}
