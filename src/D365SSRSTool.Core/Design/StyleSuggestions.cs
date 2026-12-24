using System.Drawing;
using System.Globalization;
using System.Xml;
using D365KnowledgeBase.Reports;

namespace D365SSRSTool.Core.Design;

/// <summary>
/// What the lists of the style properties propose, any other value being accepted: colors, fonts, sizes and formats, those
/// the design already uses first (the most used one on top), so a report keeps to its own.
/// </summary>
public sealed class StyleSuggestions(RdlDocument document, IReadOnlyList<string> installedFonts)
{
    private const int UsedShown = 12;

    private static readonly string[] FontSizes = ["6pt", "7pt", "8pt", "9pt", "10pt", "11pt", "12pt", "14pt", "16pt", "18pt", "20pt", "24pt", "28pt", "36pt"];
    private static readonly string[] BorderWidths = ["0.25pt", "0.5pt", "0.75pt", "1pt", "1.5pt", "2pt", "3pt"];

    private static readonly string[] CommonFormats =
    [
        "N0", "N2", "#,##0.00", "#,##0.00;(#,##0.00)", "0", "P0", "P2", "C2",
        "d", "D", "t", "g", "yyyy-MM-dd", "dd/MM/yyyy", "MM/dd/yyyy", "HH:mm",
    ];

    // The names .NET knows but Windows' own (ActiveBorder...): those SSRS's color list has.
    private static readonly IReadOnlyList<string> ColorNames =
        [.. Enum.GetValues<KnownColor>().Where(c => c is >= KnownColor.Transparent and <= KnownColor.YellowGreen).Select(c => c.ToString())];

    private readonly Dictionary<string, IReadOnlyList<string>> _read = [];

    /// <summary>The values proposed for a style property (<c>Color</c>, <c>FontFamily</c>...); null when it has no list.</summary>
    public IReadOnlyList<string>? For(string property)
    {
        if (_read.TryGetValue(property, out IReadOnlyList<string>? read)) return read;
        IReadOnlyList<string>? values = property switch
        {
            "Color" or "BackgroundColor" => List(Used("Color", "BackgroundColor"), ColorNames),
            "FontFamily" => List(Used("FontFamily"), installedFonts),
            "FontSize" => List([], FontSizes),
            "Width" => BorderWidths,
            "Format" => List([.. Used("Format"), .. ServerFormats()], CommonFormats),
            _ => null,
        };
        return values is null ? null : _read[property] = values;
    }

    /// <summary>True for a color SSRS takes: a name, <c>#RRGGBB</c> or <c>#AARRGGBB</c>.</summary>
    public static bool IsColor(string text)
    {
        if (text.StartsWith('#'))
            return text.Length is 7 or 9 && uint.TryParse(text.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out _);
        return Color.FromName(text.Replace("Grey", "Gray", StringComparison.OrdinalIgnoreCase)).IsKnownColor;
    }

    private static IReadOnlyList<string> List(IEnumerable<string> used, IEnumerable<string> known) =>
        [.. used.Concat(known).Distinct(StringComparer.OrdinalIgnoreCase)];

    // The constants the design's styles hold for these properties, the most used first.
    private IEnumerable<string> Used(params string[] properties) => Values(properties).Where(v => !RdlExpression.IsExpression(v)).Take(UsedShown);

    // The formats taken from an extended data type (NumberFormats.Of), which are expressions.
    private IEnumerable<string> ServerFormats() =>
        Values(["Format"]).Where(v => v.Contains("GetExtendedDataTypeFormat(", StringComparison.OrdinalIgnoreCase) && !v.Contains("Fields!", StringComparison.OrdinalIgnoreCase)).Take(UsedShown);

    private IEnumerable<string> Values(string[] properties) =>
        document.Xml.SelectNodes("//*[" + string.Join(" or ", properties.Select(p => $"local-name()='{p}'")) + "]")!.Cast<XmlElement>()
            .Select(e => e.InnerText.Trim()).Where(t => t.Length > 0)
            .GroupBy(t => t, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.Key);
}
