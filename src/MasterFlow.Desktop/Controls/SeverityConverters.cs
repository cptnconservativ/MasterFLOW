using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media;
using MasterFlow.Hydraulics;

namespace MasterFlow.Desktop.Controls;

/// <summary>Colour for a message's severity: red errors, amber warnings, grey notes. Mid tones that read on light and dark panes.</summary>
public sealed class SeverityBrushConverter : IValueConverter
{
    public static readonly SeverityBrushConverter Instance = new();
    public static readonly IBrush ErrorBrush = new SolidColorBrush(Color.Parse("#D23F3F"));
    public static readonly IBrush WarningBrush = new SolidColorBrush(Color.Parse("#C7860A"));
    public static readonly IBrush InfoBrush = new SolidColorBrush(Color.Parse("#7A8796"));

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        MessageSeverity.Error => ErrorBrush,
        MessageSeverity.Warning => WarningBrush,
        _ => InfoBrush,
    };

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>Short label for a message's severity, shown as a coloured tag: ERROR, WARNING, NOTE.</summary>
public sealed class SeverityLabelConverter : IValueConverter
{
    public static readonly SeverityLabelConverter Instance = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        MessageSeverity.Error => "ERROR",
        MessageSeverity.Warning => "WARNING",
        _ => "NOTE",
    };

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}
