using MasterFlow.Application.Licensing;
using MasterFlow.Application.Tools;
using MasterFlow.Desktop.ViewModels;

namespace MasterFlow.Desktop.Tests;

/// <summary>Design tools window usability: grouped, searchable list; locked marks; stale-result flag.</summary>
public class DesignToolsUxTests
{
    [Fact]
    public void EveryToolHasACategory_AndTheListIsGroupedUnderHeadings()
    {
        Assert.All(DesignTools.All, t => Assert.NotEqual("Other", DesignToolCatalog.Category(t)));
        var vm = new MainViewModel().Tools;
        Assert.True(vm.ToolList[0].IsHeader);
        Assert.Equal(DesignTools.All.Count, vm.ToolList.Count(i => i.IsTool));
        Assert.Equal("HYDROLOGY", vm.ToolList[0].Text);
    }

    [Fact]
    public void Search_FiltersByNameDescriptionOrCategory_AndEnterPicksFirstMatch()
    {
        var vm = new MainViewModel().Tools;
        vm.SearchText = "culvert";
        Assert.Contains(vm.ToolList, i => i.Tool?.Id == "hds5-culvert");
        Assert.DoesNotContain(vm.ToolList, i => i.Tool?.Id == "rational-rapid-city");
        vm.SelectFirstMatch();
        Assert.Equal("hds5-culvert", vm.SelectedTool?.Id);
        vm.SearchText = "zzzz no such tool";
        Assert.True(vm.NoToolsMatch);
    }

    [Fact]
    public void PremiumToolsAreMarkedLockedUnderFree_AndHeadingsCannotBeSelected()
    {
        var main = new MainViewModel();
        var vm = main.Tools;
        Assert.Equal("★ locked", vm.ToolList.First(i => i.Tool?.Id == "network-optimizer").Badge);
        Assert.Equal("", vm.ToolList.First(i => i.Tool?.Id == "rational-rapid-city").Badge);
        vm.SelectedTool = DesignTools.Find("network-optimizer");
        Assert.True(vm.IsLocked);
        Assert.Contains("Premium", vm.LockedText);
        vm.SelectedListItem = vm.ToolList[0];   // a heading
        Assert.Equal("network-optimizer", vm.SelectedTool?.Id);
        main.License = new LicenseState(LicenseStatus.Valid, new LicensePayload { Licensee = "Test", Features = ["*"] }, "");
        Assert.False(vm.IsLocked);
        Assert.Equal("★", vm.ToolList.First(i => i.Tool?.Id == "network-optimizer").Badge);
    }

    [Fact]
    public void EditingAfterRun_FlagsTheResultAsStale_UntilTheNextRun()
    {
        var vm = new MainViewModel().Tools;
        vm.SelectedTool = DesignTools.Find("rational-rapid-city");
        vm.Run();
        Assert.False(vm.IsStale);
        vm.InputText += "\n# edited";
        Assert.True(vm.IsStale);
        vm.Run();
        Assert.False(vm.IsStale);
    }
}

/// <summary>Messages are listed errors first with counts, in the tools window and the network window.</summary>
public class MessageListTests
{
    [Fact]
    public void ToolMessages_AreSortedErrorsFirst_WithCounts()
    {
        var vm = new MainViewModel().Tools;
        vm.SelectedTool = DesignTools.Find("low-pressure-sewer");
        vm.InputText = vm.InputText.Replace("method = rational", "method = bogus");
        vm.Run();
        Assert.Equal(MasterFlow.Hydraulics.MessageSeverity.Error, vm.Messages[0].Severity);
        var sev = vm.Messages.Select(m => (int)m.Severity).ToList();
        Assert.Equal(sev.OrderByDescending(x => x), sev);
        Assert.Matches(@"^\d+ errors? · \d+ warnings? · \d+ notes?$", vm.MessageSummary);
    }

    [Fact]
    public void Counts_UseSingularAndPlural()
    {
        var m = new[] { MasterFlow.Hydraulics.CalcMessage.Error("E", "x"), MasterFlow.Hydraulics.CalcMessage.Warning("W", "y"), MasterFlow.Hydraulics.CalcMessage.Warning("W", "z") };
        Assert.Equal("1 error · 2 warnings · 0 notes", DesignToolsViewModel.MessageCounts(m));
        Assert.Equal("No messages.", DesignToolsViewModel.MessageCounts([]));
    }
}

/// <summary>The Run button works off the window's thread and keeps the result tied to the tool and input it ran.</summary>
public class BackgroundRunTests
{
    [Fact]
    public async Task RunInBackground_ShowsTheResult_AndClearsBusy()
    {
        var vm = new MainViewModel().Tools;
        vm.SelectedTool = DesignTools.Find("rational-rapid-city");
        await vm.RunInBackgroundCommand.ExecuteAsync(null);
        Assert.NotNull(vm.Result);
        Assert.False(vm.IsRunning);
        Assert.False(vm.IsStale);
    }

    [Fact]
    public async Task SwitchingToolsDuringARun_DropsTheOldResult()
    {
        var vm = new MainViewModel().Tools;
        vm.SelectedTool = DesignTools.Find("rational-rapid-city");
        var run = vm.RunInBackgroundCommand.ExecuteAsync(null);
        vm.SelectedTool = DesignTools.Find("low-pressure-sewer");
        await run;
        Assert.True(vm.Result is null || vm.Result.Title.Contains("grinder", StringComparison.OrdinalIgnoreCase));
    }
}

/// <summary>Starred and recently run tools are listed first and kept in the user settings.</summary>
public class FavoriteToolsTests
{
    [Fact]
    public void StarAndRun_ListToolsFirst_AndPersist()
    {
        var dir = Path.Combine(Path.GetTempPath(), "mf-fav-" + Guid.NewGuid().ToString("N"));
        try
        {
            var main = new MainViewModel { Store = new MasterFlow.Persistence.UserDataStore(dir) };
            var vm = main.Tools;
            vm.SelectedTool = DesignTools.Find("low-pressure-sewer");
            vm.ToggleFavoriteCommand.Execute(null);
            Assert.True(vm.IsFavorite);
            vm.SelectedTool = DesignTools.Find("rational-rapid-city");
            vm.Run();
            Assert.Equal("★ FAVOURITES", vm.ToolList[0].Text);
            Assert.Equal("low-pressure-sewer", vm.ToolList[1].Tool?.Id);
            Assert.Equal("RECENTLY RUN", vm.ToolList[2].Text);
            Assert.Equal("rational-rapid-city", vm.ToolList[3].Tool?.Id);

            // A new window (or a restart) reads them back; a search shows only matches.
            var again = new MainViewModel { Store = new MasterFlow.Persistence.UserDataStore(dir) }.Tools;
            Assert.Equal("low-pressure-sewer", again.ToolList[1].Tool?.Id);
            again.SearchText = "culvert";
            Assert.DoesNotContain(again.ToolList, i => i.Text == "★ FAVOURITES");
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }
}

/// <summary>Window sizes and the last design tool come back after a restart.</summary>
public class RememberLayoutTests
{
    [Fact]
    public void LastTool_AndWindowLayout_RoundTripThroughSettings()
    {
        var dir = Path.Combine(Path.GetTempPath(), "mf-layout-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new MasterFlow.Persistence.UserDataStore(dir);
            var vm = new MainViewModel { Store = store }.Tools;
            vm.SelectedTool = DesignTools.Find("low-pressure-sewer");
            vm.RememberSelection();
            store.SaveSettings(store.LoadSettings().WithWindow("DesignTools", new MasterFlow.Persistence.WindowLayout(10, 20, 1200, 700, false)));

            var again = new MainViewModel { Store = new MasterFlow.Persistence.UserDataStore(dir) }.Tools;
            again.EnsureSelection();
            Assert.Equal("low-pressure-sewer", again.SelectedTool?.Id);
            var l = new MasterFlow.Persistence.UserDataStore(dir).LoadSettings().Windows["DesignTools"];
            Assert.Equal((10, 20, 1200.0, 700.0, false), (l.X, l.Y, l.Width, l.Height, l.Maximized));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    [Fact]
    public void UnknownLastTool_FallsBackToTheFirst()
    {
        var dir = Path.Combine(Path.GetTempPath(), "mf-layout-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new MasterFlow.Persistence.UserDataStore(dir);
            store.SaveSettings(store.LoadSettings() with { LastToolId = "no-such-tool" });
            var vm = new MainViewModel { Store = store }.Tools;
            vm.EnsureSelection();
            Assert.Equal(DesignTools.All[0].Id, vm.SelectedTool?.Id);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }
}

/// <summary>The Parameters tab lists every input the tool knows and what the current input sets.</summary>
public class ParametersTabTests
{
    [Fact]
    public void Parameters_ShowSampleAndYourValues_AndAddMissingAddsComments()
    {
        var vm = new MainViewModel().Tools;
        vm.SelectedTool = DesignTools.Find("low-pressure-sewer");
        Assert.Equal("Parameters", vm.ParametersHeader);              // the sample sets every key
        var c = Assert.Single(vm.Parameters, p => p.Name == "C");
        Assert.Equal("130", c.SampleValue);
        Assert.Equal("Hazen-Williams (conservative; new PVC is about 150)", c.Note);
        vm.InputText = string.Join("\n", vm.InputText.Split('\n').Where(l => !l.TrimStart().StartsWith("C =")));
        Assert.Equal("Parameters (1 not set)", vm.ParametersHeader);
        vm.AddMissingParametersCommand.Execute(null);
        Assert.Contains("# C = 130    # Hazen-Williams (conservative; new PVC is about 150)", vm.InputText);
        Assert.Equal("Parameters (1 not set)", vm.ParametersHeader);   // still a comment: the default applies until it is uncommented
    }
}
