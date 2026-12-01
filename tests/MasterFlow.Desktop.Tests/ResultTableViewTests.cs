using MasterFlow.Application.Tools;
using MasterFlow.Desktop.ViewModels;

namespace MasterFlow.Desktop.Tests;

/// <summary>Tool results show as grids, with rows that fail a check painted.</summary>
public class ResultTableViewTests
{
    [Fact]
    public void FailingAndCheckRows_AreMarked_NumbersRightAligned()
    {
        var t = new ToolTable("Checks", ["Item", "Value", "Check"],
        [
            ["A", 1.5, "OK"],
            ["B", 2.0, "FAILS"],
            ["C", 3.0, "CHECK"],
            ["D", 4.0, "OVERFLOW note"],   // a word that merely starts with OVER is not a status
        ]);
        var v = ResultTableView.From(t);
        Assert.False(v.Rows[0].Fails);
        Assert.True(v.Rows[1].Fails);
        Assert.True(v.Rows[2].Warns && !v.Rows[2].Fails);
        Assert.False(v.Rows[3].Fails);
        Assert.True(v.Rows[0].Cells[1].IsNumber);
        Assert.True(v.Rows[1].Cells[2].IsStatus);
        Assert.Equal(3, v.Header.Count);
    }

    [Fact]
    public void Run_FillsTheGrids()
    {
        var vm = new MainViewModel().Tools;
        vm.SelectedTool = DesignTools.Find("rational-rapid-city");
        Assert.Empty(vm.ResultTables);
        vm.Run();
        Assert.Equal(vm.Result!.Tables.Count, vm.ResultTables.Count);
        Assert.StartsWith("Tables", vm.TablesHeader);
    }
}
