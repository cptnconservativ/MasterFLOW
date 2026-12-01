using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MasterFlow.Application.Licensing;
using MasterFlow.Application.Tools;
using MasterFlow.Domain;
using MasterFlow.Reporting;

namespace MasterFlow.Desktop.ViewModels;

/// <summary>
/// The Design tools window: pick a tool, edit its text input (kept per tool and saved with the project), Run,
/// read the result, copy it, save it as HTML or Excel, and apply a network change when the tool offers one.
/// </summary>
public sealed partial class DesignToolsViewModel : ObservableObject
{
    private readonly MainViewModel _main;
    private readonly Dictionary<string, string> _inputs = new();
    private bool _switching;

    public DesignToolsViewModel(MainViewModel main) { _main = main; _inputText = ""; LoadToolPreferences(); }

    /// <summary>Selects the first tool when none is selected (the window calls this when it opens, so the sample uses the current network).</summary>
    public void EnsureSelection() { SelectedTool ??= (_main.Store?.LoadSettings().LastToolId is { } id ? DesignTools.Find(id) : null) ?? Tools.FirstOrDefault(); }

    /// <summary>Keeps the selected tool in the user settings so the window reopens on it (called when the window closes).</summary>
    public void RememberSelection()
    {
        if (SelectedTool is null || _main.Store is not { } store) return;
        try { store.SaveSettings(store.LoadSettings() with { LastToolId = SelectedTool.Id }); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* a convenience only */ }
    }

    public IReadOnlyList<IDesignTool> Tools { get; } = DesignTools.All;
    [ObservableProperty] private IDesignTool? _selectedTool;
    [ObservableProperty] private string _inputText;
    [ObservableProperty] private ToolResult? _result;

    /// <summary>The result's tables as grids (Tables tab), with failing rows marked; empty before a run.</summary>
    public IReadOnlyList<ResultTableView> ResultTables => Result?.Tables.Select(ResultTableView.From).ToList() ?? [];
    /// <summary>The result's summary lines, shown above the grids.</summary>
    public string ResultSummary => Result is null ? "" : string.Join("\n", Result.Summary);
    /// <summary>Count of table rows that fail a check, shown on the Tables tab.</summary>
    public string TablesHeader => ResultTables.Sum(t => t.Rows.Count(r => r.Fails)) is var n and > 0 ? $"Tables ({n} failing row{(n == 1 ? "" : "s")})" : "Tables";
    partial void OnResultChanged(ToolResult? value) { OnPropertyChanged(nameof(ResultTables)); OnPropertyChanged(nameof(ResultSummary)); OnPropertyChanged(nameof(TablesHeader)); }
    [ObservableProperty] private string _resultText = "Choose a tool, edit the input (Sample fills in an example) and press Run.";
    [ObservableProperty] private bool _canApply;
    /// <summary>The last run's messages, errors first, then warnings, then notes (assumptions and sources).</summary>
    public ObservableCollection<Hydraulics.CalcMessage> Messages { get; } = [];

    /// <summary>Counts above the message list, e.g. "1 error · 3 warnings · 5 notes"; empty before a run.</summary>
    public string MessageSummary => Result is null ? "" : MessageCounts(Messages);
    public bool HasMessages => Messages.Count > 0;

    public static string MessageCounts(IEnumerable<Hydraulics.CalcMessage> messages)
    {
        var list = messages.ToList();
        static string N(int n, string what) => $"{n} {what}{(n == 1 ? "" : "s")}";
        int e = list.Count(m => m.Severity == Hydraulics.MessageSeverity.Error), w = list.Count(m => m.Severity == Hydraulics.MessageSeverity.Warning);
        return list.Count == 0 ? "No messages." : $"{N(e, "error")} · {N(w, "warning")} · {N(list.Count - e - w, "note")}";
    }

    public string Description => SelectedTool is null ? "" : (PremiumFeatures.IsPremium(SelectedTool) ? "★ Premium. " : "") + SelectedTool.Description;

    /// <summary>Selected tool's heading (name and category) for the panel above the input.</summary>
    public string Heading => SelectedTool is null ? "No tool selected" : SelectedTool.Name;
    public string CategoryText => SelectedTool is null ? "" : DesignToolCatalog.Category(SelectedTool);

    /// <summary>True when the selected Premium tool cannot run under the current license; the window shows how to unlock it.</summary>
    public bool IsLocked => SelectedTool is not null && PremiumFeatures.ForTool(SelectedTool.Id) is { } f && !_main.License.Allows(f.Id);
    public string LockedText => SelectedTool is not null && PremiumFeatures.ForTool(SelectedTool.Id) is { } f
        ? $"This is a Premium tool, part of \u201c{f.Name}\u201d. You can edit the input and load the sample; Run needs a Premium license key, entered under License at the foot of the tool list."
        : "";

    // ---- Tool list: grouped by subject, searchable, with Premium and locked marks ----

    /// <summary>One row of the tool list: a category heading (Tool is null) or a tool.</summary>
    public sealed record ToolListItem(string Text, IDesignTool? Tool, string Badge)
    {
        public bool IsHeader => Tool is null;
        public bool IsTool => Tool is not null;
        public bool HasBadge => Badge.Length > 0;
    }

    public ObservableCollection<ToolListItem> ToolList { get; } = [];
    [ObservableProperty] private string _searchText = "";
    [ObservableProperty] private ToolListItem? _selectedListItem;
    public bool NoToolsMatch => ToolList.Count == 0;

    partial void OnSearchTextChanged(string value) => RebuildToolList();

    partial void OnSelectedListItemChanged(ToolListItem? value)
    {
        if (value?.Tool is { } t) { if (!ReferenceEquals(t, SelectedTool)) SelectedTool = t; }
        else if (value is not null) SelectedListItem = ToolList.FirstOrDefault(i => ReferenceEquals(i.Tool, SelectedTool));   // headings are not selectable
    }

    // ---- Favourites and recently run tools (kept in the user settings, not the project) ----
    private List<string> _favorites = [];
    private List<string> _recent = [];

    /// <summary>Reads the starred and recently run tools from the user settings (called when the settings store is set).</summary>
    public void LoadToolPreferences()
    {
        var s = _main.Store?.LoadSettings();
        _favorites = s?.FavoriteTools.ToList() ?? [];
        _recent = s?.RecentTools.ToList() ?? [];
        RebuildToolList();
        OnPropertyChanged(nameof(IsFavorite)); OnPropertyChanged(nameof(FavoriteLabel));
    }

    public bool IsFavorite => SelectedTool is not null && _favorites.Contains(SelectedTool.Id);
    public string FavoriteLabel => IsFavorite ? "★ Favourite" : "☆ Add to favourites";

    [RelayCommand]
    private void ToggleFavorite()
    {
        if (SelectedTool is null) return;
        bool fav = !IsFavorite;
        _favorites = fav ? [.. _favorites.Where(t => t != SelectedTool.Id), SelectedTool.Id] : _favorites.Where(t => t != SelectedTool.Id).ToList();
        SaveSettings(s => s.WithFavoriteTool(SelectedTool.Id, fav));
        RebuildToolList();
        OnPropertyChanged(nameof(IsFavorite)); OnPropertyChanged(nameof(FavoriteLabel));
    }

    private void NoteRecent(IDesignTool tool)
    {
        if (_recent.FirstOrDefault() == tool.Id) return;
        _recent = [tool.Id, .. _recent.Where(t => t != tool.Id).Take(MasterFlow.Persistence.AppSettings.MaxRecentTools - 1)];
        SaveSettings(s => s.WithRecentTool(tool.Id));
        RebuildToolList();
    }

    private void SaveSettings(Func<MasterFlow.Persistence.AppSettings, MasterFlow.Persistence.AppSettings> change)
    {
        if (_main.Store is not { } store) return;
        try { store.SaveSettings(change(store.LoadSettings())); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* a convenience only */ }
    }

    private void RebuildToolList()
    {
        ToolList.Clear();
        // With no search, starred tools and the last few run come first, then every tool by subject.
        if (string.IsNullOrWhiteSpace(SearchText))
        {
            void Group(string heading, IEnumerable<string> ids)
            {
                var tools = ids.Select(DesignTools.Find).OfType<IDesignTool>().ToList();
                if (tools.Count == 0) return;
                ToolList.Add(new ToolListItem(heading, null, ""));
                foreach (var t in tools) ToolList.Add(new ToolListItem(t.Name, t, Badge(t)));
            }
            Group("★ FAVOURITES", _favorites);
            Group("RECENTLY RUN", _recent.Where(id => !_favorites.Contains(id)));
        }
        string? last = null;
        foreach (var (cat, tool) in DesignToolCatalog.Grouped(Tools, SearchText))
        {
            if (cat != last) { ToolList.Add(new ToolListItem(cat.ToUpperInvariant(), null, "")); last = cat; }
            ToolList.Add(new ToolListItem(tool.Name, tool, Badge(tool)));
        }
        SelectedListItem = ToolList.FirstOrDefault(i => i.Tool is not null && ReferenceEquals(i.Tool, SelectedTool));
        OnPropertyChanged(nameof(NoToolsMatch));
    }

    private string Badge(IDesignTool tool) => PremiumFeatures.ForTool(tool.Id) is not { } f ? "" : _main.License.Allows(f.Id) ? "★" : "★ locked";

    /// <summary>Enter in the search box: pick the first tool whose name matches, else the first match of any kind.</summary>
    public void SelectFirstMatch()
    {
        var tools = ToolList.Where(i => i.Tool is not null).ToList();
        var byName = tools.FirstOrDefault(i => SearchText.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(w => i.Text.Contains(w, StringComparison.OrdinalIgnoreCase)));
        if ((byName ?? tools.FirstOrDefault()) is { } first) SelectedListItem = first;
    }

    /// <summary>True after the input changed since the last Run, so the result on screen no longer matches it.</summary>
    [ObservableProperty] private bool _isStale;

    /// <summary>License key box (Premium); Activate checks it offline and keeps it in the user settings.</summary>
    [ObservableProperty] private string _licenseKeyText = "";
    public string LicenseSummary => _main.License.Summary;

    public void RefreshLicense()
    {
        OnPropertyChanged(nameof(LicenseSummary));
        OnPropertyChanged(nameof(IsLocked));
        OnPropertyChanged(nameof(LockedText));
        RebuildToolList();
    }

    [RelayCommand]
    private void ActivateLicense()
    {
        var state = _main.ActivateLicense(LicenseKeyText);
        _main.StatusMessage = state.Status switch
        {
            LicenseStatus.Valid => state.Summary,
            LicenseStatus.None => "License key cleared: MasterFlow Free.",
            _ => state.Message,
        };
        if (state.Status is LicenseStatus.Valid or LicenseStatus.None) LicenseKeyText = "";
        RefreshLicense();
    }

    public DesignToolContext Context()
    {
        var net = _main.SelectedNetwork;
        StormNetwork? model = null;
        if (net is not null) { var (m, errs) = net.BuildModel(); if (errs.Count == 0) model = m; }
        var project = _main.ToProject();
        return new DesignToolContext(model?.Units ?? _main.Selected?.Units ?? UnitSystem.USCustomary, model, net?.Result)
        {
            Project = project.Info,
            ToolInputs = SavedInputs(),
            Calculations = project.Calculations,
            Networks = _main.Networks.Select(n => { var (m, e) = n.BuildModel(); return (Model: e.Count == 0 ? m : null, n.Result); })
                .Where(x => x.Model is not null).Select(x => (x.Model!, x.Result)).ToList(),
            // Tools run from inside another tool (the report builder) follow the same license gate as the Run button.
            MayRun = t => PremiumFeatures.ForTool(t.Id) is not { } f || _main.License.Allows(f.Id),
            LoadProject = MasterFlow.Persistence.ProjectFile.Load,
        };
    }

    partial void OnSelectedToolChanged(IDesignTool? oldValue, IDesignTool? newValue)
    {
        if (oldValue is not null) _inputs[oldValue.Id] = InputText;
        _sampleText = null;
        _switching = true;
        InputText = newValue is null ? "" : _inputs.TryGetValue(newValue.Id, out var t) ? t : newValue.SampleInput(Context());
        _switching = false;
        Result = null; CanApply = false; Messages.Clear(); IsStale = false;
        OnPropertyChanged(nameof(MessageSummary)); OnPropertyChanged(nameof(HasMessages));
        ResultText = "Press Run (F5 or Ctrl+Enter) to calculate. Sample replaces the input with a worked example.";
        OnPropertyChanged(nameof(Description));
        OnPropertyChanged(nameof(IsFavorite)); OnPropertyChanged(nameof(FavoriteLabel));
        OnPropertyChanged(nameof(Heading));
        OnPropertyChanged(nameof(CategoryText));
        OnPropertyChanged(nameof(IsLocked));
        OnPropertyChanged(nameof(LockedText));
        if (SelectedListItem?.Tool != newValue) SelectedListItem = ToolList.FirstOrDefault(i => i.Tool is not null && ReferenceEquals(i.Tool, newValue));
    }

    // The selected tool's sample, made once per selection (a sample can read the network, so it is not rebuilt per keystroke).
    private string? _sampleText;
    private string SampleText() => _sampleText ??= SelectedTool?.SampleInput(Context()) ?? "";

    /// <summary>True while the input is the tool's worked example, unchanged: the window shows a banner and a run is marked in its report.</summary>
    public bool IsSampleInput => SelectedTool is not null && SampleInputCheck.IsSample(InputText, SampleText());

    // ---- Parameters: every input the tool knows (from its sample), with the value this input gives it ----

    /// <summary>One row of the Parameters list.</summary>
    public sealed record ParameterRow(string Name, string SampleValue, string YourValue, string Note, bool IsSet, bool IsTable);

    private string ReferenceSample() => SampleText();

    /// <summary>The tool's inputs: name, the sample's value, the value in the current input (blank = default), and the sample's note (units, source).</summary>
    public IReadOnlyList<ParameterRow> Parameters
    {
        get
        {
            if (SelectedTool is null) return [];
            var mine = ToolInput.Parse(InputText);
            return ParameterReference.FromSample(ReferenceSample()).Select(p => p.IsTable
                ? new ParameterRow(p.Display, "", mine.HasSection(p.Section) ? $"{mine.Rows(p.Section).Count} row(s)" : "", p.Note, mine.HasSection(p.Section), true)
                : new ParameterRow(p.Display, p.SampleValue, mine.Text(p.FullKey) ?? "", p.Note, mine.Has(p.FullKey), false)).ToList();
        }
    }

    /// <summary>Tab title, e.g. "Parameters (3 not set)".</summary>
    public string ParametersHeader => Parameters.Count(p => !p.IsSet && !p.IsTable) is var n and > 0 ? $"Parameters ({n} not set)" : "Parameters";

    /// <summary>Adds every key the input leaves out, commented out with the sample's value and note, so all options are visible.</summary>
    [RelayCommand]
    private void AddMissingParameters()
    {
        if (SelectedTool is null) return;
        int n = ParameterReference.Missing(InputText, ReferenceSample()).Count;
        InputText = ParameterReference.AddMissingAsComments(InputText, ReferenceSample());
        _main.StatusMessage = n == 0 ? "The input already sets every key the sample uses." : $"Added {n} key(s) as comments. Remove the leading # and set a value to use one; until then the tool's default applies.";
    }

    partial void OnInputTextChanged(string value)
    {
        OnPropertyChanged(nameof(IsSampleInput));
        OnPropertyChanged(nameof(Parameters)); OnPropertyChanged(nameof(ParametersHeader));
        if (_switching || SelectedTool is null) return;
        _inputs[SelectedTool.Id] = value;
        if (Result is not null) { IsStale = true; RefreshCanApply(); }
        _main.MarkDirtyFromTools();
    }

    [RelayCommand]
    private async Task LoadSample()
    {
        if (SelectedTool is null) return;
        var sample = SelectedTool.SampleInput(Context());
        // Edited input is project data: don't throw it away on a stray click.
        if (!string.IsNullOrWhiteSpace(InputText) && InputText.Trim() != sample.Trim() && _main.Dialogs is { } d
            && !await d.ConfirmDiscardAsync($"Replace your {SelectedTool.Name} input with the worked example? Your edits will be lost."))
            return;
        _sampleText = sample;
        InputText = sample;
    }

    /// <summary>The input line (zero-based) a message refers to, for selecting it when the message is clicked; null when none is found.</summary>
    public int? LineForMessage(string message) => InputLocator.Line(InputText, message);

    /// <summary>
    /// What the result on screen was calculated from: the tool, its exact input text, and the storm network that was
    /// selected (with its input version) when the run started. Reports print <see cref="Input"/>, never the edited text,
    /// and Apply to network only writes back to <see cref="Network"/> while it is still selected and unedited.
    /// </summary>
    public sealed record RunSource(IDesignTool Tool, string Input, NetworkViewModel? Network, long NetworkVersion);

    /// <summary>The source of <see cref="Result"/>; null before a run.</summary>
    public RunSource? LastRun { get; private set; }

    /// <summary>Runs the selected tool on this thread (tests, the manual screenshot tool). The window uses <see cref="RunInBackgroundCommand"/>.</summary>
    public void Run()
    {
        if (SelectedTool is null) return;
        var (tool, input, ctx) = (SelectedTool, InputText, Context());
        var source = new RunSource(tool, input, _main.SelectedNetwork, _main.SelectedNetwork?.InputVersion ?? 0);
        Show(source, Compute(tool, input, ctx));
    }

    /// <summary>True while a tool runs in the background; the window shows a busy bar and Run waits.</summary>
    [ObservableProperty] private bool _isRunning;

    /// <summary>
    /// Runs the selected tool off the window's thread so a long run (dynamic wave, river profile, batch scenarios, an
    /// Atlas 14 download) does not freeze the window. The context is built first, on this thread; the tools are pure.
    /// If another tool is selected before it finishes, the result is dropped; if the input was edited, it is shown as stale.
    /// </summary>
    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task RunInBackground()
    {
        if (SelectedTool is null) return;
        var (tool, input, ctx) = (SelectedTool, InputText, Context());
        var source = new RunSource(tool, input, _main.SelectedNetwork, _main.SelectedNetwork?.InputVersion ?? 0);
        IsRunning = true;
        _main.StatusMessage = $"{tool.Name}: running…";
        try
        {
            var r = await Task.Run(() => Compute(tool, input, ctx));
            if (!ReferenceEquals(tool, SelectedTool)) { _main.StatusMessage = $"{tool.Name}: finished after you switched tools; run it again to see the result."; return; }
            Show(source, r);
        }
        finally { IsRunning = false; }
    }

    private ToolResult Compute(IDesignTool tool, string input, DesignToolContext ctx)
    {
        try { return InputUsage.Run(tool, input, ctx, () => PremiumFeatures.Run(tool, input, ctx, _main.License)); }
        catch (Exception ex) { return ToolResult.Failed(tool.Name, Hydraulics.CalcMessage.Error("E-TL-999", "The tool stopped with an internal error: " + ex.Message)); }
    }

    private void Show(RunSource source, ToolResult r)
    {
        var (tool, input) = (source.Tool, source.Input);
        r = SampleInputCheck.Mark(r, input, SampleText());
        LastRun = source;
        Result = r;
        IsStale = input != InputText;
        NoteRecent(tool);
        ResultText = DesignTools.ToText(r);
        Messages.Clear();
        foreach (var m in r.Messages.OrderByDescending(m => m.Severity)) Messages.Add(m);   // stable: keeps the tool's order within a severity
        OnPropertyChanged(nameof(MessageSummary)); OnPropertyChanged(nameof(HasMessages));
        CanApply = ApplyBlockedReason() is null;
        _main.StatusMessage = r.Succeeded ? $"{tool.Name}: done." + (CanApply ? " " + r.UpdateDescription + " Press Apply to network to use it." : "")
                                          : $"{tool.Name}: {r.Messages.Count(m => m.Severity == Hydraulics.MessageSeverity.Error)} error(s); see Messages.";
    }

    /// <summary>Shows the full report (tables, charts and figures) in the default browser, without asking for a file name.</summary>
    [RelayCommand]
    private async Task OpenReport()
    {
        if (Result is null || _main.Dialogs is null) return;
        var dir = Path.Combine(Path.GetTempPath(), "MasterFlow", "reports");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, Safe(SelectedTool?.Name ?? "tool") + ".html");
        await File.WriteAllTextAsync(path, BuildHtml()!);
        _main.Dialogs.OpenWithShell(path);
        _main.StatusMessage = "Report opened in your browser. Use Save… to keep a copy with the project.";
    }

    /// <summary>
    /// Why the result on screen may not be applied to the selected network, or null when it may: the result must come
    /// from a run on the network that is selected now, neither the network's inputs nor the tool input may have changed
    /// since that run, and the same tool must be selected.
    /// </summary>
    public string? ApplyBlockedReason()
    {
        if (Result?.UpdatedNetwork is null || LastRun is not { } run) return "This result has no network change to apply.";
        if (_main.SelectedNetwork is not { } vm) return "No storm network is selected.";
        if (!ReferenceEquals(run.Tool, SelectedTool)) return "Another tool is selected; run it again.";
        if (run.Network is null) return "The tool ran with no storm network selected; select the network and run it again.";
        if (!ReferenceEquals(run.Network, vm) || !_main.Networks.Contains(run.Network))
            return $"The result was calculated for \"{run.Network.Name}\", not the selected network \"{vm.Name}\". Select \"{run.Network.Name}\" or run the tool again.";
        if (vm.InputVersion != run.NetworkVersion) return $"\"{vm.Name}\" was edited after the run; run the tool again.";
        if (run.Input != InputText) return "The tool input was edited after the run; run the tool again.";
        return null;
    }

    /// <summary>Re-evaluates <see cref="CanApply"/> (the main window calls this when the selected network changes or a network is edited).</summary>
    public void RefreshCanApply()
    {
        if (Result?.UpdatedNetwork is null) { CanApply = false; return; }
        CanApply = ApplyBlockedReason() is null;
    }

    [RelayCommand]
    public void ApplyToNetwork()
    {
        if (Result?.UpdatedNetwork is not { } n) return;
        if (ApplyBlockedReason() is { } why)
        {
            CanApply = false;
            _main.StatusMessage = "Not applied: " + why;
            return;
        }
        var vm = _main.SelectedNetwork!;
        vm.ApplyChanges(n, Result.UpdateDescription ?? "Updated by a design tool.");
        CanApply = false;
        _main.StatusMessage = (Result.UpdateDescription ?? "Network updated.") + " The network was re-solved.";
    }

    [RelayCommand]
    private async Task Copy()
    {
        if (Result is null || _main.Dialogs is null) return;
        await _main.Dialogs.SetClipboardAsync(DesignTools.ToText(Result) + "\n" + DesignTools.ToDelimited(Result));
        _main.StatusMessage = "Tool result copied (text, then tab-separated tables).";
    }

    /// <summary>The input the result on screen was calculated from (reports print it, not the text edited since).</summary>
    public string ReportInput => LastRun?.Input ?? InputText;

    public string? BuildHtml() => Result is null ? null : ToolReport.ToHtml(_main.ToProject().Info, Result, ReportInput, MainViewModel.AppVersion);
    public byte[]? BuildPdf() => Result is null ? null : ToolReport.ToPdf(_main.ToProject().Info, Result, ReportInput, _main.NetworkReportOptions());
    public byte[]? BuildWorkbook() => Result is null ? null : XlsxWriter.ToBytes(ToolReport.ToSheets(Result));
    public byte[]? BuildDocx() => Result?.Report is { } doc ? DrainageReportWriter.ToDocx(_main.ToProject().Info, doc, _main.NetworkReportOptions()) : null;

    [RelayCommand]
    private async Task SaveReport()
    {
        if (Result is null || _main.Dialogs is null) return;
        var files = Result.Files.Select(f => (Path.GetExtension(f.FileName), f.Description)).ToArray();
        string? path;
        if (Result.Report is not null)
            path = await _main.Dialogs.PickSaveAsync(Safe(Result.Report.Title) + ".pdf", ".pdf", "PDF report", (".docx", "Word document"), (".html", "HTML report"), (".xlsx", "Excel workbook"));
        else if (Result.Files.Count > 0)   // a tool that makes a drawing offers it first
            path = await _main.Dialogs.PickSaveAsync(Result.Files[0].FileName, Path.GetExtension(Result.Files[0].FileName), Result.Files[0].Description,
                [.. files.Skip(1), (".html", "HTML report"), (".pdf", "PDF report"), (".xlsx", "Excel workbook")]);
        else
            path = await _main.Dialogs.PickSaveAsync(Safe(SelectedTool?.Name ?? "tool") + ".html", ".html", "HTML report", (".pdf", "PDF report"), (".xlsx", "Excel workbook"));
        if (path is null) return;
        if (Result.Files.FirstOrDefault(f => path.EndsWith(Path.GetExtension(f.FileName), StringComparison.OrdinalIgnoreCase)) is { } file)
        {
            await File.WriteAllBytesAsync(path, file.Content);
            _main.StatusMessage = $"Saved {path}.";
            return;
        }
        if (path.EndsWith(".docx", StringComparison.OrdinalIgnoreCase)) await File.WriteAllBytesAsync(path, BuildDocx()!);
        else if (path.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase)) await File.WriteAllBytesAsync(path, BuildWorkbook()!);
        else if (path.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)) await File.WriteAllBytesAsync(path, BuildPdf()!);
        else await File.WriteAllTextAsync(path, BuildHtml()!);
        _main.StatusMessage = $"Saved {path}.";
    }

    private static string Safe(string s) => new(s.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '-' : c).ToArray());

    public IReadOnlyDictionary<string, string> SavedInputs()
    {
        if (SelectedTool is not null) _inputs[SelectedTool.Id] = InputText;
        return new Dictionary<string, string>(_inputs);
    }

    public void LoadInputs(IReadOnlyDictionary<string, string> inputs)
    {
        _inputs.Clear();
        foreach (var (k, v) in inputs) _inputs[k] = v;
        _switching = true;
        InputText = SelectedTool is null ? "" : _inputs.TryGetValue(SelectedTool.Id, out var t) ? t : "";
        _switching = false;
        Result = null; CanApply = false; Messages.Clear(); IsStale = false;
        OnPropertyChanged(nameof(MessageSummary)); OnPropertyChanged(nameof(HasMessages));
    }
}
