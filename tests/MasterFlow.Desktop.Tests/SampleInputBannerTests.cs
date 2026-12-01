using MasterFlow.Application.Tools;
using MasterFlow.Desktop.ViewModels;

namespace MasterFlow.Desktop.Tests;

/// <summary>A run on a tool's unchanged worked example is flagged on screen and in the result that goes to reports.</summary>
public class SampleInputBannerTests
{
    [Fact]
    public void UnchangedSample_ShowsBanner_AndMarksTheResult()
    {
        var vm = new MainViewModel().Tools;
        vm.SelectedTool = DesignTools.Find("rational-rapid-city");
        Assert.True(vm.IsSampleInput);
        vm.Run();
        Assert.StartsWith("WORKED EXAMPLE INPUT", vm.Result!.Summary[0]);
        Assert.Contains(vm.Result.Messages, m => m.Code == SampleInputCheck.Code);
    }

    [Fact]
    public void EditedValue_ClearsBanner_ButACommentDoesNot()
    {
        var vm = new MainViewModel().Tools;
        vm.SelectedTool = DesignTools.Find("rational-rapid-city");
        vm.InputText += "\n# reviewed for project 26-001\n";
        Assert.True(vm.IsSampleInput);   // a comment alone changes no data
        var first = vm.InputText.Split('\n').First(l => l.Contains('=') && !l.TrimStart().StartsWith('#'));
        vm.InputText = vm.InputText.Replace(first, first + "1");
        Assert.False(vm.IsSampleInput);
        vm.Run();
        Assert.DoesNotContain(vm.Result!.Messages, m => m.Code == SampleInputCheck.Code);
    }

    [Fact]
    public void IsSample_IgnoresLineEndingsAndTrailingBlanks()
    {
        Assert.True(SampleInputCheck.IsSample("a = 1\r\n\r\nb = 2  \n", "a = 1\nb = 2"));
        Assert.False(SampleInputCheck.IsSample("a = 1\nb = 3", "a = 1\nb = 2"));
    }
}
