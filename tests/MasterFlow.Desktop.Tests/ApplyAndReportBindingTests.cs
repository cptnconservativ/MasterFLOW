using MasterFlow.Desktop.ViewModels;
using MasterFlow.Persistence;

namespace MasterFlow.Desktop.Tests;

/// <summary>
/// Review defects 3 and 9: a design-tool result is tied to the network and input it was calculated from. Apply to
/// network refuses a different network, an edited network or an edited input; reports print the input of the run.
/// </summary>
public class ApplyAndReportBindingTests
{
    private static MainViewModel WithTwoNetworks(out NetworkViewModel a, out NetworkViewModel b)
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "MasterFlow.slnx"))) d = d.Parent;
        var vm = MainViewModel.CreateWithSample();
        vm.ImportLandXmlBytes(File.ReadAllBytes(Path.Combine(d!.FullName, "docs", "samples", "storm-network.xml")), "storm.xml");
        a = vm.SelectedNetwork!;
        vm.NewNetworkCommand.Execute(null);
        b = vm.SelectedNetwork!;
        b.Name = "Network B";
        b.PipesText = "B1\tX\tY\tCircular\t15\t\t50\t100\t99.5\t0.013\t2";
        vm.SelectedNetwork = a;
        return vm;
    }

    private static string Snapshot(NetworkViewModel n) =>
        System.Text.RegularExpressions.Regex.Replace(ProjectFile.Serialize(new MasterFlow.Domain.Project { Networks = [n.ToModel()] }), "\"\\d{4}-\\d{2}-\\d{2}T[^\"]*\"", "\"t\"");

    private static DesignToolsViewModel RunRational(MainViewModel vm)
    {
        var tools = vm.Tools;
        tools.SelectedTool = MasterFlow.Application.Tools.DesignTools.Find("rational-rapid-city");
        tools.Run();
        Assert.True(tools.Result!.Succeeded, tools.ResultText);
        Assert.NotNull(tools.Result.UpdatedNetwork);
        Assert.True(tools.CanApply);
        return tools;
    }

    [Fact]
    public void Apply_AfterSwitchingNetworks_IsRejected_AndNeitherNetworkChanges()
    {
        var vm = WithTwoNetworks(out var a, out var b);
        var tools = RunRational(vm);
        string sa = Snapshot(a), sb = Snapshot(b);
        vm.SelectedNetwork = b;
        Assert.False(tools.CanApply);
        tools.ApplyToNetwork();
        Assert.Equal(sa, Snapshot(a));
        Assert.Equal(sb, Snapshot(b));
        Assert.Equal("Network B", b.Name);
        Assert.StartsWith("Not applied:", vm.StatusMessage);
        Assert.Contains("Network B", vm.StatusMessage);
        // back on the source network, unedited: Apply works again
        vm.SelectedNetwork = a;
        Assert.True(tools.CanApply);
    }

    [Fact]
    public void Apply_AfterEditingTheSourceNetwork_IsRejected()
    {
        var vm = WithTwoNetworks(out var a, out var b);
        var tools = RunRational(vm);
        a.TailwaterElevation = "95.5";
        Assert.False(tools.CanApply);
        string sa = Snapshot(a), sb = Snapshot(b);
        tools.ApplyToNetwork();
        Assert.Equal(sa, Snapshot(a));
        Assert.Equal(sb, Snapshot(b));
        Assert.Contains("edited after the run", vm.StatusMessage);
    }

    [Fact]
    public void Apply_AfterEditingTheToolInput_IsRejected()
    {
        var vm = WithTwoNetworks(out var a, out var b);
        var tools = RunRational(vm);
        tools.InputText += "\n# changed";
        Assert.False(tools.CanApply);
        string sa = Snapshot(a), sb = Snapshot(b);
        tools.ApplyToNetwork();
        Assert.Equal(sa, Snapshot(a));
        Assert.Equal(sb, Snapshot(b));
        Assert.Contains("tool input was edited", vm.StatusMessage);
    }

    [Fact]
    public void RunAndApply_StillUpdatesTheSourceNetwork()
    {
        var vm = WithTwoNetworks(out var a, out var b);
        string sb = Snapshot(b);
        var tools = RunRational(vm);
        tools.ApplyToNetwork();
        var cb = a.ToModel().Structures.Single(s => s.Name == "CB-1");
        Assert.True(cb.Inflow > 0);
        Assert.Equal(sb, Snapshot(b));
        Assert.False(tools.CanApply);   // applied once; the network changed
    }

    private static DesignToolsViewModel RunDetention(MainViewModel vm, out string original)
    {
        var tools = vm.Tools;
        tools.SelectedTool = MasterFlow.Application.Tools.DesignTools.Find("detention-routing");
        tools.InputText = tools.InputText.Replace("area = 12 ", "area = 12.5 ");
        original = tools.InputText;
        tools.Run();
        Assert.True(tools.Result!.Succeeded, tools.ResultText);
        return tools;
    }

    [Fact]
    public void HtmlReport_PrintsTheInputOfTheRun_NotTheEditedInput()
    {
        var vm = MainViewModel.CreateWithSample();
        var tools = RunDetention(vm, out _);
        string before = tools.BuildHtml()!;
        Assert.Contains("area = 12.5 ", before);
        tools.InputText = tools.InputText.Replace("area = 12.5 ", "area = 40 ");
        Assert.True(tools.IsStale);
        string after = tools.BuildHtml()!;
        Assert.Contains("area = 12.5 ", after);
        Assert.DoesNotContain("area = 40 ", after);
        Assert.Equal(Strip(before), Strip(after));        // same run, same report (apart from the time stamp)
    }

    [Fact]
    public void PdfReport_PrintsTheInputOfTheRun_NotTheEditedInput()
    {
        var vm = MainViewModel.CreateWithSample();
        var tools = RunDetention(vm, out _);
        tools.InputText = tools.InputText.Replace("area = 12.5 ", "area = 40 ");
        string text = PdfText(tools.BuildPdf()!);
        if (text.Length == 0) return;   // pdftotext not installed
        Assert.Contains("area = 12.5", text);
        Assert.DoesNotContain("area = 40", text);
    }

    private static string Strip(string html) => System.Text.RegularExpressions.Regex.Replace(html, @"\d{4}-\d{2}-\d{2}[ T]\d{2}:\d{2}(:\d{2})?[^<]*", "");

    private static string PdfText(byte[] pdf)
    {
        string dir = Path.Combine(Path.GetTempPath(), $"mf-pdf-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllBytes(Path.Combine(dir, "r.pdf"), pdf);
            var psi = new System.Diagnostics.ProcessStartInfo("pdftotext", [Path.Combine(dir, "r.pdf"), "-"]) { RedirectStandardOutput = true };
            using var p = System.Diagnostics.Process.Start(psi)!;
            string text = p.StandardOutput.ReadToEnd();
            p.WaitForExit();
            return text;
        }
        catch (System.ComponentModel.Win32Exception) { return ""; }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
    }
}
