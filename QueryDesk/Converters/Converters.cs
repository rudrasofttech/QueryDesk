using System.Globalization;
using System.Windows;
using System.Windows.Data;
using QueryDesk.Core.Text;

namespace QueryDesk.Views;

public sealed class InverseBoolConverter : IValueConverter
{
    public static InverseBoolConverter Instance { get; } = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value is not true;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => value is not true;
}

public sealed class InverseBoolToVisibilityConverter : IValueConverter
{
    public static InverseBoolToVisibilityConverter Instance { get; } = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Null/empty → Collapsed. With ConverterParameter="invert": null/empty → Visible.</summary>
public sealed class NullToCollapsedConverter : IValueConverter
{
    public static NullToCollapsedConverter Instance { get; } = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        bool isEmpty = value is null || value is string { Length: 0 };
        if (parameter is "invert")
        {
            isEmpty = !isEmpty;
        }

        return isEmpty ? Visibility.Collapsed : Visibility.Visible;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Grid cell text. Runs only for realised (visible) cells thanks to virtualization.</summary>
public sealed class CellDisplayConverter : IValueConverter
{
    private readonly int _maxLength;

    public CellDisplayConverter(int maxLength) => _maxLength = maxLength;

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        ValueFormatter.ToDisplayString(value, _maxLength);

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
