using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace Rackster.App.Util;

/// <summary>
/// Visible when the bound value equals the ConverterParameter (string compare), Collapsed otherwise.
/// Overview cards use it to show exactly one visualization variant per card:
/// Visibility="{Binding CpuStyle.Current, Converter={StaticResource VizStyleToVisibility}, ConverterParameter=ring-donut}".
/// </summary>
public sealed class VizStyleToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => string.Equals(value as string, parameter as string, StringComparison.Ordinal)
            ? Visibility.Visible
            : Visibility.Collapsed;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

/// <summary>
/// Visible when the bound style id is listed in the ConverterParameter (comma-separated),
/// Collapsed otherwise. Keeps a card's secondary trend sparkline only for the variants that
/// don't already render their own trend (hidden for sparkline-area / minimal-digital).
/// </summary>
public sealed class StyleInListToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var style = value as string ?? "";
        foreach (var id in (parameter as string ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            if (string.Equals(id, style, StringComparison.Ordinal)) return Visibility.Visible;
        return Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}