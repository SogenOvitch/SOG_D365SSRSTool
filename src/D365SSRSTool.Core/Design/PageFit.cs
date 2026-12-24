using System.Globalization;
using D365KnowledgeBase.Reports;

namespace D365SSRSTool.Core.Design;

/// <summary>
/// Whether a section's body fits across its page: body width times the columns, the spacing between them and the left
/// and right margins against the page width. Values the RDL leaves out take the schema's defaults (page 8.5in wide,
/// margins 0, one column, 0.5in between columns).
/// </summary>
public sealed record PageFit(double PageWidth, double LeftMargin, double RightMargin, int Columns, double ColumnSpacing, double BodyWidth)
{
    /// <summary>The width a body may take: the page less its margins, shared among the columns.</summary>
    public double Printable => (PageWidth - LeftMargin - RightMargin - ColumnSpacing * (Columns - 1)) / Columns;

    /// <summary>The page width the body, its columns and the margins need.</summary>
    public double Needed => BodyWidth * Columns + ColumnSpacing * (Columns - 1) + LeftMargin + RightMargin;

    public bool Fits => Needed <= PageWidth + 1e-6;

    public static PageFit Of(RdlSection section)
    {
        // 2008 on: Columns and ColumnSpacing are page setup; in 2005, the body's.
        System.Xml.XmlElement? columnsOwner = section.Page == section.Element ? section.Body : section.Page;
        string? columnsText = RdlItems.Child(columnsOwner, "Columns")?.InnerText;
        int columns = int.TryParse(columnsText, NumberStyles.Integer, CultureInfo.InvariantCulture, out int c) && c > 0 ? c : 1;
        return new PageFit(Inches(section.PageWidth, 8.5), Inches(section.LeftMargin, 0), Inches(section.RightMargin, 0), columns,
                           Inches(RdlItems.Child(columnsOwner, "ColumnSpacing")?.InnerText, 0.5),
                           Inches(section.Width, 0));
    }

    /// <summary>"Body 7.35in + margins 0.9in = 8.25in of a page 8.27in wide: fits." (columns named when more than one).</summary>
    public string Describe()
    {
        string body = Columns == 1 ? $"Body {In(BodyWidth)}" : $"Body {In(BodyWidth)} x {Columns} columns + spacing {In(ColumnSpacing * (Columns - 1))}";
        string sum = $"{body} + margins {In(LeftMargin + RightMargin)} = {In(Needed)} of a page {In(PageWidth)} wide";
        return Fits ? $"{sum}: fits." : $"{sum}: {In(Needed - PageWidth)} too wide.";
    }

    private static string In(double inches) => Math.Round(inches, 3).ToString("0.###", CultureInfo.InvariantCulture) + "in";

    private static double Inches(string? text, double fallback) =>
        !string.IsNullOrWhiteSpace(text) && RdlSize.TryParse(text, out RdlSize size) ? size.Inches : fallback;
}
