using Avalonia;
using Avalonia.Controls;
using MasterFlow.Desktop.ViewModels;
using MasterFlow.Persistence;

namespace MasterFlow.Desktop.Views;

/// <summary>
/// Remembers where each window was and how big, in the user settings, and puts it back there next time. A saved
/// position that is no longer on any screen (a monitor was unplugged) is ignored and the window opens where Avalonia
/// would put it.
/// </summary>
public static class WindowPlacement
{
    public static void Attach(Window window, string name)
    {
        window.Opened += (_, _) =>
        {
            if (Store(window)?.LoadSettings().Windows.TryGetValue(name, out var l) != true || l is null) return;
            if (l.Width >= window.MinWidth && l.Height >= window.MinHeight) { window.Width = l.Width; window.Height = l.Height; }
            var pos = new PixelPoint(l.X, l.Y);
            if (window.Screens.All.Any(s => s.WorkingArea.Contains(pos + new PixelPoint(40, 20)))) window.Position = pos;
            if (l.Maximized) window.WindowState = WindowState.Maximized;
        };
        window.Closing += (_, e) =>
        {
            if (e.Cancel || Store(window) is not { } store) return;
            bool max = window.WindowState == WindowState.Maximized;
            var layout = new WindowLayout(window.Position.X, window.Position.Y, window.Bounds.Width, window.Bounds.Height, max);
            // A maximized window keeps the size it had before, so un-maximizing next time still gives a sensible window.
            if (max && store.LoadSettings().Windows.TryGetValue(name, out var old)) layout = old with { Maximized = true };
            try { store.SaveSettings(store.LoadSettings().WithWindow(name, layout)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* a convenience only */ }
        };
    }

    private static UserDataStore? Store(Window w) => (w.DataContext as MainViewModel)?.Store;
}
