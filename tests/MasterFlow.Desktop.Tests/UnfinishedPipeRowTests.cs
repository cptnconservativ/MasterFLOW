using MasterFlow.Desktop.ViewModels;
using MasterFlow.Domain;
using MasterFlow.Persistence;

namespace MasterFlow.Desktop.Tests;

/// <summary>Review defect 4: a pipe row that cannot be read yet must survive save, reopen, autosave and recovery.</summary>
public class UnfinishedPipeRowTests
{
    private const string Finished = "P1\tMH-1\tMH-2\tCircular\t18\t\t100\t101\t100.5\t0.013\t5";
    private const string Unfinished = "P2\tMH-2\tOUT\tCircular\t18\t\t120\t100.4\t99.8";   // n and Q not entered yet

    private static string TempDir() { string d = Path.Combine(Path.GetTempPath(), $"mf-draft-{Guid.NewGuid():N}"); Directory.CreateDirectory(d); return d; }

    private static MainViewModel WithUnfinishedRow()
    {
        var vm = MainViewModel.CreateWithSample();
        vm.NewNetworkCommand.Execute(null);
        var n = vm.SelectedNetwork!;
        n.Name = "Main St";
        n.PipesText = Finished + "\n" + Unfinished;
        n.StructuresText = "MH-1\tmanhole\t106\nMH-2\tmanhole\t105\nOUT\toutfall";
        Assert.True(vm.IsDirty);
        return vm;
    }

    [Fact]
    public void Save_Close_Reopen_KeepsTheUnfinishedRow_AndSaysWhichRow()
    {
        string dir = TempDir();
        try
        {
            var vm = WithUnfinishedRow();
            string path = Path.Combine(dir, "a.mfproj");
            vm.SaveTo(path);
            Assert.Contains("Main St", vm.StatusMessage);
            Assert.Contains("Line 2", vm.StatusMessage);
            Assert.Contains("Unfinished network rows", vm.StatusMessage);

            var file = ProjectFile.Load(path).Networks.Single(x => x.Name == "Main St");
            Assert.Single(file.Pipes);                      // only P1 can be solved
            Assert.Contains("P2\tMH-2\tOUT", file.PipesDraft);

            var reopened = new MainViewModel();
            reopened.LoadFrom(path);
            var n = reopened.Networks.Single(x => x.Name == "Main St");
            Assert.Contains(Unfinished, n.PipesText);
            Assert.Contains(Finished, n.PipesText);
            Assert.False(reopened.IsDirty);

            // Finish the row: the draft goes away and the pipe is saved normally.
            n.PipesText = Finished + "\n" + Unfinished + "\t0.013\t5";
            reopened.SaveTo(path);
            var done = ProjectFile.Load(path).Networks.Single(x => x.Name == "Main St");
            Assert.Equal(2, done.Pipes.Count);
            Assert.Null(done.PipesDraft);
            Assert.DoesNotContain("Unfinished", reopened.StatusMessage);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task Autosave_AndRecovery_KeepTheUnfinishedRow()
    {
        string dir = TempDir();
        try
        {
            var vm = WithUnfinishedRow();
            vm.Store = new UserDataStore(Path.Combine(dir, "user"));
            Assert.True(vm.Autosave());

            var vm2 = new MainViewModel { Store = new UserDataStore(Path.Combine(dir, "user")) };
            Assert.True(await vm2.CheckRecoveryAsync());
            var n = vm2.Networks.Single(x => x.Name == "Main St");
            Assert.Contains(Unfinished, n.PipesText);
            Assert.True(vm2.IsDirty);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void OlderProjects_WithoutDrafts_StillOpen()
    {
        string json = ProjectFile.Serialize(new Project { Networks = [new StormNetwork { Name = "Old", Pipes = [new NetworkPipe { Name = "P", From = "A", To = "B", Rise = 1.5, Span = 1.5, Length = 100, UpstreamInvert = 101, DownstreamInvert = 100, ManningN = 0.013, Discharge = 5 }] }] });
        var node = System.Text.Json.Nodes.JsonNode.Parse(json)!;
        var net = node["project"]!["networks"]![0]!.AsObject();
        net.Remove("pipesDraft"); net.Remove("structuresDraft");    // as written before drafts existed
        json = node.ToJsonString();
        Assert.DoesNotContain("Draft", json);
        var p = ProjectFile.Deserialize(json);
        Assert.Null(p.Networks[0].PipesDraft);
        var vm = NetworkViewModel.FromModel(p.Networks[0]);
        Assert.Contains("P\tA\tB\t", vm.PipesText);
        Assert.Empty(vm.UnfinishedRows());
    }
}
