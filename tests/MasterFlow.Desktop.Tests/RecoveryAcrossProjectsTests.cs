using MasterFlow.Desktop.ViewModels;
using MasterFlow.Persistence;

namespace MasterFlow.Desktop.Tests;

/// <summary>
/// Review defect 8: opening project B (double-click) must not hide or erase project A's crash-recovery copy. Each
/// session is simulated with its own <see cref="UserDataStore"/> on the same folder, as each MasterFlow process has.
/// </summary>
public class RecoveryAcrossProjectsTests
{
    private sealed class Dialogs(RecoveryChoice choice) : IDialogService
    {
        public int Asked { get; private set; }
        public string? Message { get; private set; }
        public Task<RecoveryChoice> AskRecoveryAsync(string message) { Asked++; Message = message; return Task.FromResult(choice); }
        public Task<string?> PickOpenProjectAsync() => Task.FromResult<string?>(null);
        public Task<string?> PickSaveAsync(string suggestedName, string extension, string description, params (string Extension, string Description)[] alternatives) => Task.FromResult<string?>(null);
        public Task SetClipboardAsync(string text) => Task.CompletedTask;
        public void OpenWithShell(string path) { }
        public Task<bool> ConfirmDiscardAsync(string message) => Task.FromResult(true);
        public Task<string?> PickImageAsync() => Task.FromResult<string?>(null);
        public Task<string?> PickOpenFileAsync(string title, string description, params string[] patterns) => Task.FromResult<string?>(null);
    }

    private sealed record Setup(string Dir, string User, string PathA, string PathB);

    /// <summary>Session 1 edits A, autosaves, then "crashes" (never closes). B is a saved project on disk.</summary>
    private static Setup CrashWithA()
    {
        string dir = Path.Combine(Path.GetTempPath(), "mf-recab-" + Guid.NewGuid().ToString("N"));
        string user = Path.Combine(dir, "user");
        string a = Path.Combine(dir, "A.mfproj"), b = Path.Combine(dir, "B.mfproj");
        Directory.CreateDirectory(dir);
        var vmB = MainViewModel.CreateWithSample();
        vmB.ProjectName = "Project B";
        vmB.SaveTo(b);
        var vmA = MainViewModel.CreateWithSample();
        vmA.Store = new UserDataStore(user);
        vmA.ProjectName = "Project A";
        vmA.SaveTo(a);
        vmA.Selected!.Title = "A: unsaved edit";
        Assert.True(vmA.Autosave());
        return new(dir, user, a, b);
    }

    /// <summary>Session 2: launched by double-clicking B (the app opens B, then shows the window and checks recovery).</summary>
    private static async Task<(MainViewModel Vm, Dialogs D)> LaunchWithB(Setup s, RecoveryChoice choice, string? path = null)
    {
        var vm = MainViewModel.CreateWithSample();
        vm.Store = new UserDataStore(s.User);
        var d = new Dialogs(choice);
        vm.Dialogs = d;
        vm.LoadFrom(path ?? s.PathB);
        await vm.CheckRecoveryAsync();
        return (vm, d);
    }

    private static bool ACopyExists(Setup s) =>
        new UserDataStore(s.User).FindRecoveries().Any(r => new UserDataStore(s.User).LoadRecovery(r).Calculations.Any(c => c.Title == "A: unsaved edit"));

    [Fact]
    public async Task OpeningB_StillAsksAboutA_AndKeepForLaterKeepsIt()
    {
        var s = CrashWithA();
        try
        {
            var (vm, d) = await LaunchWithB(s, RecoveryChoice.SetAside);
            Assert.Equal(1, d.Asked);
            Assert.Contains("A.mfproj", d.Message);
            Assert.Contains("Restore replaces B.mfproj", d.Message);
            Assert.Equal("Project B", vm.ProjectName);
            var kept = Directory.GetFiles(new UserDataStore(s.User).RecoveredDirectory).Single();
            Assert.Contains("A: unsaved edit", ProjectFile.Load(kept).Calculations.Select(c => c.Title));
        }
        finally { Directory.Delete(s.Dir, true); }
    }

    [Theory]
    [InlineData("close")]
    [InlineData("save")]
    [InlineData("autosave")]
    public async Task UsingB_WithoutResolving_NeverErasesA(string action)
    {
        var s = CrashWithA();
        try
        {
            // The prompt is dismissed (Keep for later would move it; here the user closes the dialog by answering later):
            // simulate an unanswered prompt by not checking at all, as before the fix.
            var vm = MainViewModel.CreateWithSample();
            vm.Store = new UserDataStore(s.User);
            vm.LoadFrom(s.PathB);
            switch (action)
            {
                case "close": Assert.True(await vm.ConfirmCloseAsync()); break;
                case "save": vm.ProjectName = "B edited"; vm.SaveTo(s.PathB); break;
                case "autosave": vm.ProjectName = "B edited"; Assert.True(vm.Autosave()); Assert.True(await vm.ConfirmCloseAsync()); break;
            }
            Assert.True(ACopyExists(s), $"A's recovery copy was lost after {action} in B");
            // the next start-up still offers it
            var next = new Dialogs(RecoveryChoice.Restore);
            var vm3 = MainViewModel.CreateWithSample();
            vm3.Store = new UserDataStore(s.User);
            vm3.Dialogs = next;
            Assert.True(await vm3.CheckRecoveryAsync());
            Assert.Contains(vm3.Calculations, c => c.Title == "A: unsaved edit");
        }
        finally { Directory.Delete(s.Dir, true); }
    }

    [Fact]
    public async Task BFailsToLoad_AIsStillOffered()
    {
        var s = CrashWithA();
        try
        {
            File.WriteAllText(s.PathB, "{ not a project");
            var (vm, d) = await LaunchWithB(s, RecoveryChoice.Restore);
            Assert.Equal(1, d.Asked);
            Assert.Contains(vm.Calculations, c => c.Title == "A: unsaved edit");
            Assert.True(vm.IsDirty);
        }
        finally { Directory.Delete(s.Dir, true); }
    }

    [Fact]
    public async Task Restore_TakesOverTheCopy_AndSavingClearsIt()
    {
        var s = CrashWithA();
        try
        {
            var (vm, _) = await LaunchWithB(s, RecoveryChoice.Restore);
            Assert.Contains(vm.Calculations, c => c.Title == "A: unsaved edit");
            Assert.Equal(Path.GetFullPath(s.PathA), Path.GetFullPath(vm.FilePath!));
            Assert.Single(new UserDataStore(s.User).FindRecoveries());   // only this session's copy, not two
            vm.SaveTo(vm.FilePath!);
            Assert.Empty(new UserDataStore(s.User).FindRecoveries());
            Assert.Contains("A: unsaved edit", ProjectFile.Load(s.PathA).Calculations.Select(c => c.Title));
        }
        finally { Directory.Delete(s.Dir, true); }
    }

    [Fact]
    public async Task Discard_DeletesOnlyA()
    {
        var s = CrashWithA();
        try
        {
            var (vm, d) = await LaunchWithB(s, RecoveryChoice.Discard);
            Assert.Equal(1, d.Asked);
            Assert.False(ACopyExists(s));
            Assert.Equal("Project B", vm.ProjectName);
            Assert.False(Directory.Exists(new UserDataStore(s.User).RecoveredDirectory));
        }
        finally { Directory.Delete(s.Dir, true); }
    }
}
