using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media.Imaging;

namespace D365SSRSTool;

/// <summary>True ↔ false.</summary>
public sealed class InverseBoolConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is not true;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => value is not true;
}

/// <summary>Collapsed when true, the opposite of WPF's BooleanToVisibilityConverter.</summary>
public sealed class BoolToCollapsedConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is true ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>Visible when the value is null (<see cref="WhenNull"/> true) or when it is not (false).</summary>
public sealed class NullToVisibilityConverter : IValueConverter
{
    public bool WhenNull { get; set; } = true;

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        (value is null) == WhenNull ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>
/// The end of a long path, which tells more than its start: <c>TablixRowHierarchy/TablixMembers/.../GroupExpression</c>
/// becomes <c>…/Group/GroupExpressions/GroupExpression</c>.
/// </summary>
public sealed class PathTailConverter : IValueConverter
{
    public int Segments { get; set; } = 3;

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        string path = value as string ?? string.Empty;
        string[] parts = path.Split('/');
        return parts.Length <= Segments ? path : "…/" + string.Join("/", parts[^Segments..]);
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>An RDL color (a name, <c>#RRGGBB</c>) → its brush; nothing for Transparent and for what is no color.</summary>
public sealed class RdlColorConverter : IValueConverter
{
    public object? Convert(object value, Type targetType, object parameter, CultureInfo culture) => Controls.RdlBrushes.Color(value as string);

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Not null → true: enables what needs a value.</summary>
public sealed class NotNullConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is not null;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>
/// An image file loaded whole into memory: the file is not kept open, so the engine can delete it, and a new render
/// with the same path is read again (no image cache).
/// </summary>
public sealed class FileImageConverter : IValueConverter
{
    public object? Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not string path || !File.Exists(path)) return null;
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
            image.UriSource = new Uri(path);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or FileFormatException)
        {
            return null;
        }
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
