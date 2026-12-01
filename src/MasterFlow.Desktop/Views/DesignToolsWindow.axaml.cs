using Avalonia.Controls;
using Avalonia.Input;
using MasterFlow.Desktop.ViewModels;

namespace MasterFlow.Desktop.Views;

/// <summary>Design tools: a searchable, grouped tool list on the left; the selected tool's input and result on the right.</summary>
public partial class DesignToolsWindow : Window
{
    public DesignToolsWindow()
    {
        InitializeComponent();
        WindowPlacement.Attach(this, "DesignTools");
        Opened += (_, _) => (DataContext as MainViewModel)?.Tools.EnsureSelection();
        Closing += (_, _) => (DataContext as MainViewModel)?.Tools.RememberSelection();
        // Tunnel so Ctrl+Enter reaches the window before the multi-line input box takes it as a new line.
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (DataContext is not MainViewModel vm) return;
            bool ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta);
            if (e.Key == Key.F5 || (ctrl && e.Key == Key.Enter)) { vm.Tools.RunInBackgroundCommand.Execute(null); e.Handled = true; }
            else if (ctrl && e.Key == Key.F) { SearchBox.Focus(); SearchBox.SelectAll(); e.Handled = true; }
            else if (e.Key == Key.Enter && SearchBox.IsFocused) { vm.Tools.SelectFirstMatch(); e.Handled = true; }
            else if (e.Key == Key.Escape && SearchBox.IsFocused) { vm.Tools.SearchText = ""; e.Handled = true; }
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
    }

    /// <summary>Clicking a message selects the input line it is about (a quoted value, a named key or a row label).</summary>
    private void OnMessageTapped(object? sender, Avalonia.Input.TappedEventArgs e)
    {
        if (DataContext is not MainViewModel vm || sender is not Control { DataContext: MasterFlow.Hydraulics.CalcMessage msg }) return;
        string text = $"{msg.Severity} [{msg.Code}] {msg.Text}";
        if (vm.Tools.LineForMessage(text) is not { } line)
        {
            vm.StatusMessage = "This message does not point at a single input line.";
            return;
        }
        var (start, length) = MasterFlow.Application.Tools.InputLocator.Span(InputBox.Text ?? "", line);
        InputTabs.SelectedIndex = 0;   // the Input tab, if Parameters was showing
        InputBox.Focus();
        InputBox.SelectionStart = start;
        InputBox.SelectionEnd = start + length;
        InputBox.CaretIndex = start + length;
        vm.StatusMessage = $"Input line {line + 1} selected.";
    }
}
