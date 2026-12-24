using D365KnowledgeBase.Reports;

namespace D365SSRSTool.Core.Design;

/// <summary>What a new item asks for before it is added (<see cref="AddableKind.Inputs"/>).</summary>
public enum ItemInput
{
    /// <summary>A chart's type, or an indicator's set of icons: one of a list.</summary>
    Type,
    /// <summary>Matrix: what its rows, and its columns, are grouped by.</summary>
    Rows,
    Columns,
    /// <summary>List: what it repeats for, each row of data when empty.</summary>
    GroupBy,
    /// <summary>Chart: a point for each value of it; a series for each value of the other.</summary>
    Category,
    Series,
    /// <summary>The figure shown: an aggregate.</summary>
    Value,
    Minimum,
    Maximum,
    Title,
    /// <summary>Subreport: the report and its design.</summary>
    Report,
    Design,
    /// <summary>Image: embedded, in a field or at an address; which; how it fits its box; a field's kind of picture.</summary>
    Source,
    Picture,
    Sizing,
    MimeType,
}

/// <summary>
/// A kind of item the toolbar's Add makes, as in Visual Studio's toolbox: its name there, the stem of a new one's name
/// (<c>Chart1</c>), its size there in inches, and what it asks for first (nothing: added at once).
/// </summary>
public sealed record AddableKind(string Name, string Stem, double Width, double Height, params ItemInput[] Inputs)
{
    /// <summary>Every kind, in the order of the list.</summary>
    /// <remarks>
    /// Visual Studio's Map is left out: it is made by a wizard, from a map of its gallery, a shapefile or a spatial
    /// query, and no report of the sample searched holds one.
    /// </remarks>
    public static IReadOnlyList<AddableKind> All { get; } =
    [
        new("Textbox", "Textbox", 1, 0.25),
        new("Rectangle", "Rectangle", 2, 1),
        new("Line", "Line", 2, 0),
        new("Image", "Image", 1, 1, ItemInput.Source, ItemInput.Picture, ItemInput.MimeType, ItemInput.Sizing),
        new("Table", "table", 3, 0.5),
        new("Matrix", "Matrix", 2, 0.5, ItemInput.Rows, ItemInput.Columns, ItemInput.Value),
        new("List", "List", 2, 1, ItemInput.GroupBy),
        new("Chart", "Chart", 3, 2, ItemInput.Type, ItemInput.Category, ItemInput.Series, ItemInput.Value, ItemInput.Title),
        new("Data bar", "DataBar", 1.5, 0.5, ItemInput.Type, ItemInput.Value),
        new("Sparkline", "Sparkline", 1.5, 1, ItemInput.Type, ItemInput.Category, ItemInput.Value),
        new("Gauge", "Gauge", 3, 2, ItemInput.Value, ItemInput.Minimum, ItemInput.Maximum),
        new("Indicator", "Indicator", 0.5, 0.5, ItemInput.Type, ItemInput.Value, ItemInput.Minimum, ItemInput.Maximum),
        new("Subreport", "Subreport", 3, 3, ItemInput.Report, ItemInput.Design),
    ];

    public static AddableKind? Find(string name) => All.FirstOrDefault(k => k.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    public bool IsSubreport => Name == "Subreport";

    public bool IsImage => Name == "Image";

    /// <summary>A tablix: sized by its rows and columns.</summary>
    public bool IsTablix => Name is "Table" or "Matrix" or "List";

    /// <summary>Reads a dataset: SSRS takes none in a page header or footer.</summary>
    public bool IsDataRegion => IsTablix || Inputs.Contains(ItemInput.Value);

    /// <summary>Groups its data itself: SSRS takes none inside a details group.</summary>
    public bool HasGroups => IsTablix || Inputs.Contains(ItemInput.Category);

    /// <summary>Whether a design of <paramref name="version"/> can hold one: state indicators came with RDL 2010.</summary>
    public bool FitsIn(RdlSchemaVersion version) => Name != "Indicator" || version >= RdlSchemaVersion.Rdl2010;

    /// <summary>The choices of <see cref="ItemInput.Type"/>, the default first; none for a kind without it.</summary>
    public IReadOnlyList<string> Types => Name switch
    {
        "Chart" => ["Column", "Stacked column", "Bar", "Stacked bar", "Line", "Area", "Pie", "Doughnut"],
        "Data bar" => ["Bar", "Column"],
        "Sparkline" => ["Column", "Line", "Area"],
        "Indicator" => DataItemBuilder.IndicatorSets,
        _ => [],
    };

    /// <summary>"a chart", "an indicator", for a message.</summary>
    public string Phrase => ("AEIOU".Contains(Name[0]) ? "an " : "a ") + Name.ToLowerInvariant();
}
