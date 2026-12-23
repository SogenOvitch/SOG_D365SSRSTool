using System.Globalization;
using System.Windows;
using System.Windows.Media;
using D365KnowledgeBase.Reports;

namespace D365SSRSTool.Controls;

/// <summary>
/// RDL style values turned into WPF ones: colors (names, <c>#RRGGBB</c>, the British <c>Grey</c> spellings SSRS
/// accepts), font weights, typefaces and sizes. Unknown values give null or the WPF default; results are cached.
/// </summary>
internal static class RdlBrushes
{
    private static readonly Dictionary<string, Brush?> Brushes = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, FontFamily> Families = new(StringComparer.OrdinalIgnoreCase);
    private static readonly BrushConverter Converter = new();

    /// <summary>The brush of an RDL color; null for <c>Transparent</c>, empty or unknown values.</summary>
    public static Brush? Color(string? color)
    {
        if (string.IsNullOrWhiteSpace(color) || color.Equals("Transparent", StringComparison.OrdinalIgnoreCase)) return null;
        if (Brushes.TryGetValue(color, out Brush? cached)) return cached;

        Brush? brush = null;
        try
        {
            brush = Converter.ConvertFromInvariantString(color.Replace("Grey", "Gray", StringComparison.OrdinalIgnoreCase)) as Brush;
            brush?.Freeze();
        }
        catch (FormatException)
        {
        }
        catch (NotSupportedException)
        {
        }
        Brushes[color] = brush;
        return brush;
    }

    public static FontWeight Weight(string? weight)
    {
        if (int.TryParse(weight, NumberStyles.Integer, CultureInfo.InvariantCulture, out int number))
            return FontWeight.FromOpenTypeWeight(Math.Clamp(number, 1, 999));
        return weight?.ToLowerInvariant() switch
        {
            "thin" => FontWeights.Thin,
            "extralight" => FontWeights.ExtraLight,
            "light" => FontWeights.Light,
            "medium" => FontWeights.Medium,
            "semibold" => FontWeights.SemiBold,
            "bold" => FontWeights.Bold,
            "extrabold" => FontWeights.ExtraBold,
            "heavy" => FontWeights.Heavy,
            _ => FontWeights.Normal,
        };
    }

    public static FontStyle Style(string? style) =>
        string.Equals(style, "Italic", StringComparison.OrdinalIgnoreCase) ? FontStyles.Italic : FontStyles.Normal;

    public static FontFamily Family(string? name)
    {
        string key = string.IsNullOrWhiteSpace(name) ? "Arial" : name;
        if (!Families.TryGetValue(key, out FontFamily? family)) Families[key] = family = new FontFamily(key);
        return family;
    }

    /// <summary>An RDL size in device-independent pixels at a scale of <paramref name="dipsPerInch"/>; 0 when not a size.</summary>
    public static double Dips(string? size, double dipsPerInch) =>
        RdlSize.TryParse(size!, out RdlSize parsed) ? parsed.Inches * dipsPerInch : 0;
}
