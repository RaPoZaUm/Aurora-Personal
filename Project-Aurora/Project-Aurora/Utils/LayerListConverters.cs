using System;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace AuroraRgb.Utils;

/// <summary>
/// Turns a layer handler into a readable type name for the layer list,
/// e.g. SolidFillLayerHandler becomes "Solid Fill".
/// </summary>
public sealed partial class LayerTypeNameConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value == null) return "";
        var name = value.GetType().Name;
        if (name.EndsWith("LayerHandler", StringComparison.Ordinal))
            name = name[..^"LayerHandler".Length];
        else if (name.EndsWith("Handler", StringComparison.Ordinal))
            name = name[..^"Handler".Length];
        return string.IsNullOrEmpty(name) ? "" : CamelCaseSplit().Replace(name, " $1");
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();

    [GeneratedRegex("(?<=[a-z0-9])([A-Z])")]
    private static partial Regex CamelCaseSplit();
}

/// <summary>
/// Turns a layer's primary colour (System.Drawing.Color) into a brush for the colour swatch.
/// </summary>
public sealed class DrawingColorToBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not System.Drawing.Color { IsEmpty: false } c) return Brushes.Transparent;
        var brush = new SolidColorBrush(Color.FromArgb(c.A, c.R, c.G, c.B));
        brush.Freeze();
        return brush;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Visible when the layer has a primary colour, so layers without one show no swatch.</summary>
public sealed class DrawingColorToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is System.Drawing.Color { IsEmpty: false, A: > 0 } ? Visibility.Visible : Visibility.Hidden;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
