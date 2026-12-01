using System.Text.Json;

namespace MasterFlow.Persistence;

/// <summary>Per-user application settings (not part of any project).</summary>
public sealed record AppSettings
{
    public const int MaxRecentFiles = 10;
    public IReadOnlyList<string> RecentFiles { get; init; } = [];

    /// <summary>The MasterFlow Premium license key the user entered (checked offline at start-up); null for Free.</summary>
    public string? LicenseKey { get; init; }

    public const int MaxRecentTools = 6;
    /// <summary>Design tool ids the user starred; listed first in the Design tools window.</summary>
    public IReadOnlyList<string> FavoriteTools { get; init; } = [];
    /// <summary>Design tool ids most recently run, newest first.</summary>
    public IReadOnlyList<string> RecentTools { get; init; } = [];

    /// <summary>Returns settings with tool <paramref name="id"/> moved to the top of the recently run tools.</summary>
    public AppSettings WithRecentTool(string id) => this with { RecentTools = new[] { id }.Concat(RecentTools.Where(t => t != id)).Take(MaxRecentTools).ToList() };

    /// <summary>Returns settings with tool <paramref name="id"/> starred or unstarred.</summary>
    public AppSettings WithFavoriteTool(string id, bool favorite) =>
        this with { FavoriteTools = favorite ? FavoriteTools.Where(t => t != id).Append(id).ToList() : FavoriteTools.Where(t => t != id).ToList() };
    /// <summary>Saved size and position of each window, by window name ("Main", "DesignTools", "Networks").</summary>
    public IReadOnlyDictionary<string, WindowLayout> Windows { get; init; } = new Dictionary<string, WindowLayout>();

    /// <summary>The design tool selected when the Design tools window last closed.</summary>
    public string? LastToolId { get; init; }

    public AppSettings WithWindow(string name, WindowLayout layout) =>
        this with { Windows = new Dictionary<string, WindowLayout>(Windows) { [name] = layout } };

    /// <summary>Returns settings with <paramref name="path"/> moved to the top of the recent list.</summary>
    public AppSettings WithRecent(string path)
    {
        string full = Path.GetFullPath(path);
        var list = new List<string> { full };
        list.AddRange(RecentFiles.Where(p => !string.Equals(p, full, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)));
        return this with { RecentFiles = list.Take(MaxRecentFiles).ToList() };
    }
}

/// <summary>A window's last position and size in screen pixels / device-independent units, and whether it was maximized.</summary>
public sealed record WindowLayout(int X, int Y, double Width, double Height, bool Maximized);

/// <summary>
/// Stores <see cref="AppSettings"/> and the autosave/recovery copy in a per-user folder
/// (%APPDATA%\MasterFlow on Windows). Nothing leaves the machine. A corrupt settings file is ignored
/// and replaced by defaults rather than stopping the application.
/// </summary>
public sealed class UserDataStore(string directory)
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public static string DefaultDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.Create), "MasterFlow");

    public string Directory { get; } = directory;
    private string SettingsPath => Path.Combine(Directory, "settings.json");
    public string LogDirectory => Path.Combine(Directory, "logs");
    /// <summary>
    /// This session's recovery copy. Every MasterFlow session autosaves to its own file (recovery-&lt;id&gt;.mfproj with a
    /// .json beside it), so opening, saving, autosaving or closing one project never overwrites or deletes a copy that
    /// another session left behind; that copy stays until the user restores, keeps or discards it. Copies from 0.13 and
    /// earlier (recovery.mfproj / recovery.json) are still found.
    /// </summary>
    public string RecoveryFile => Path.Combine(Directory, $"recovery-{_session}{ProjectFile.Extension}");
    private readonly string _session = Guid.NewGuid().ToString("N")[..12];
    private string RecoveryPath => RecoveryFile;
    private string RecoveryInfoPath => InfoPathFor(RecoveryFile);
    private static string InfoPathFor(string recoveryFile) => Path.ChangeExtension(recoveryFile, ".json");

    public AppSettings LoadSettings()
    {
        try
        {
            return File.Exists(SettingsPath) ? JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(SettingsPath), Json) ?? new() : new();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { return new(); }
    }

    public void SaveSettings(AppSettings settings) => WriteAtomic(SettingsPath, JsonSerializer.Serialize(settings, Json));

    /// <summary>Information about an autosaved copy that was not cleared by a normal save or exit.</summary>
    /// <param name="OwnerProcessId">The MasterFlow process that wrote the copy (null in files from 0.12 and earlier).</param>
    /// <param name="OwnerStartUtc">That process's start time, so a reused process id is not mistaken for it.</param>
    public sealed record Recovery(string? OriginalPath, DateTimeOffset SavedUtc, string RecoveryFile, int? OwnerProcessId = null, DateTimeOffset? OwnerStartUtc = null);

    /// <summary>Writes this session's recovery copy (never another session's). Returns true when written.</summary>
    public bool WriteRecovery(Domain.Project project, string? originalPath, string appVersion)
    {
        WriteAtomic(RecoveryPath, ProjectFile.Serialize(project, appVersion));
        WriteAtomic(RecoveryInfoPath, JsonSerializer.Serialize(new Recovery(originalPath, DateTimeOffset.UtcNow, RecoveryPath, Environment.ProcessId, CurrentProcessStartUtc()), Json));
        return true;
    }

    /// <summary>
    /// The most recent recovery copy left by a MasterFlow session that is no longer running, or null. A copy written by
    /// another MasterFlow window that is still open is that window's live autosave, not crash debris, so it is never
    /// offered. <paramref name="excludeOwn"/> leaves out this session's own copy (the start-up prompt uses it).
    /// </summary>
    public Recovery? FindRecovery(bool excludeOwn = false) => FindRecoveries(excludeOwn).FirstOrDefault();

    /// <summary>Every recovery copy not owned by another running MasterFlow, newest first.</summary>
    public IReadOnlyList<Recovery> FindRecoveries(bool excludeOwn = false)
    {
        var list = new List<Recovery>();
        IEnumerable<string> files;
        try { files = System.IO.Directory.Exists(Directory) ? System.IO.Directory.GetFiles(Directory, "recovery*" + ProjectFile.Extension) : []; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return list; }
        foreach (var file in files)
        {
            if (excludeOwn && PathsEqual(file, RecoveryPath)) continue;
            try
            {
                string info = InfoPathFor(file);
                if (!File.Exists(info)) continue;
                var r = JsonSerializer.Deserialize<Recovery>(File.ReadAllText(info), Json);
                if (r is null || IsOwnedByAnotherLiveProcess(r)) continue;
                list.Add(r with { RecoveryFile = file });
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { }
        }
        return list.OrderByDescending(r => r.SavedUtc).ToList();
    }

    private static bool PathsEqual(string a, string b) => string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    /// <summary>True when the copy was written by a different MasterFlow process that is still running.</summary>
    public static bool IsOwnedByAnotherLiveProcess(Recovery r)
    {
        if (r.OwnerProcessId is not { } pid || pid == Environment.ProcessId) return false;
        try
        {
            using var p = System.Diagnostics.Process.GetProcessById(pid);
            if (p.HasExited) return false;
            if (r.OwnerStartUtc is { } start && Math.Abs((p.StartTime.ToUniversalTime() - start.UtcDateTime).TotalSeconds) > 2) return false;
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException) { return false; }
    }

    private static DateTimeOffset? CurrentProcessStartUtc()
    {
        try { using var p = System.Diagnostics.Process.GetCurrentProcess(); return p.StartTime.ToUniversalTime(); }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException) { return null; }
    }

    /// <summary>Folder where recovery copies the user chose not to restore yet are kept.</summary>
    public string RecoveredDirectory => Path.Combine(Directory, "recovered");

    /// <summary>
    /// Moves a recovery copy (<paramref name="which"/>, or the one <see cref="FindRecovery"/> offers) to
    /// <see cref="RecoveredDirectory"/> under a dated name, so it is kept but no longer offered at start-up or
    /// overwritten by an autosave. Returns the new path, or null.
    /// </summary>
    public string? SetRecoveryAside(Recovery? which = null)
    {
        var info = which ?? FindRecovery();
        if (info is null || !File.Exists(info.RecoveryFile)) return null;
        string stamp = info.SavedUtc.ToLocalTime().ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture);
        string name = info.OriginalPath is { } o ? Path.GetFileNameWithoutExtension(o) : "unsaved project";
        System.IO.Directory.CreateDirectory(RecoveredDirectory);
        string target = Path.Combine(RecoveredDirectory, $"{name} (recovered {stamp}){ProjectFile.Extension}");
        for (int i = 2; File.Exists(target); i++)
            target = Path.Combine(RecoveredDirectory, $"{name} (recovered {stamp}) {i}{ProjectFile.Extension}");
        File.Move(info.RecoveryFile, target);
        try { File.Delete(InfoPathFor(info.RecoveryFile)); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        return target;
    }

    /// <summary>Reads a recovery copy (<paramref name="which"/>, or the one <see cref="FindRecovery"/> offers).</summary>
    public Domain.Project LoadRecovery(Recovery? which = null) =>
        ProjectFile.Load((which ?? FindRecovery())?.RecoveryFile ?? throw new ProjectFileException("There is no recovery copy."));

    /// <summary>Deletes a recovery copy the user chose to discard (or one already restored into this session).</summary>
    public void DiscardRecovery(Recovery which)
    {
        if (!PathsEqual(which.RecoveryFile, RecoveryPath) && IsOwnedByAnotherLiveProcess(which)) return;
        foreach (var p in new[] { which.RecoveryFile, InfoPathFor(which.RecoveryFile) })
            try { if (File.Exists(p)) File.Delete(p); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private string TemplatesPath => Path.Combine(Directory, "templates" + ProjectFile.Extension);

    /// <summary>User templates are stored as an ordinary project file (one calculation per template; title = template name).</summary>
    public IReadOnlyList<Domain.ChannelCalculation> LoadUserTemplates()
    {
        try { return File.Exists(TemplatesPath) ? ProjectFile.Load(TemplatesPath).Calculations : []; }
        catch (ProjectFileException) { return []; }
    }

    public void SaveUserTemplates(IReadOnlyList<Domain.ChannelCalculation> templates, string appVersion)
    {
        System.IO.Directory.CreateDirectory(Directory);
        ProjectFile.Save(new Domain.Project { Info = new Domain.ProjectInfo { Name = "MasterFlow user templates" }, Calculations = templates }, TemplatesPath, appVersion);
    }

    /// <summary>
    /// Deletes this session's recovery copy (after a save or a normal close). Copies left by other sessions, crashed or
    /// still open, are left alone: only the user's Restore, Keep for later or Discard resolves those.
    /// </summary>
    public void ClearRecovery()
    {
        foreach (var p in new[] { RecoveryPath, RecoveryInfoPath })
            try { if (File.Exists(p)) File.Delete(p); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private void WriteAtomic(string path, string text)
    {
        System.IO.Directory.CreateDirectory(Directory);
        string tmp = path + ".tmp";
        File.WriteAllText(tmp, text);
        File.Move(tmp, path, overwrite: true);
    }
}
