using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media;

namespace MasterFlow.Desktop.Controls;

/// <summary>Numbers right-aligned, text left-aligned, in the result grids.</summary>
public sealed class BoolToRightAlign : IValueConverter
{
    public static readonly BoolToRightAlign Instance = new();
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value is true ? TextAlignment.Right : TextAlignment.Left;
    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>Status words (OK, FAILS, CHECK) in bold in the result grids.</summary>
public sealed class BoolToBold : IValueConverter
{
    public static readonly BoolToBold Instance = new();
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value is true ? FontWeight.Bold : FontWeight.Normal;
    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}
