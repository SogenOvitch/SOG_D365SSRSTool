using System.Xml;

namespace D365SSRSTool.Core.Design;

/// <summary>A column of a new table: the field its detail cell shows, and the names and header text of its two cells.</summary>
public sealed record TableColumnSpec(string Field, string HeaderName, string HeaderValue, string DetailName);

/// <summary>A new table on a dataset: its name, its columns left to right, where it goes, and the font of its text.</summary>
public sealed record TableSpec(string Name, string DataSet, IReadOnlyList<TableColumnSpec> Columns, double Top, double Left, TextLook Look);

/// <summary>
/// A table as D365's designs hold one (a sample of 14 reports, 36 tables of a header row and a details row): named
/// <c>table1</c>, a header row kept with the details (<c>KeepWithGroup</c> After, <c>KeepTogether</c>), its cells bold
/// and ruled below; the details group <c>table1_Details_Group</c> with the data element names Visual Studio gives
/// it (<c>Detail</c>, <c>Detail_Collection</c>); one detail cell per field (<c>=Fields!Name.Value</c>).
/// </summary>
public static class TableBuilder
{
    /// <summary>
    /// A new matrix, as Visual Studio's: a row group and a column group, each with a header cell that shows its value, an
    /// empty corner, and one body cell with <paramref name="value"/>.
    /// </summary>
    /// <param name="names">The names of its textboxes: the corner, the column header, the row header, the value.</param>
    public static XmlElement BuildMatrix(XmlDocument xml, string ns, string name, string dataSet, (string Name, string Expression) rows,
                                         (string Name, string Expression) columns, string value, (string Corner, string Column, string Row, string Value) names,
                                         double top, double left, TextLook look)
    {
        XmlElement Add(XmlElement parent, string child, string? text = null) => RdlItems.Add(xml, ns, parent, child, text);
        XmlElement tablix = xml.CreateElement("Tablix", ns);
        tablix.SetAttribute("Name", name);
        Add(Add(Add(Add(Add(tablix, "TablixCorner"), "TablixCornerRows"), "TablixCornerRow"), "TablixCornerCell"), "CellContents")
            .AppendChild(RdlItems.CellTextbox(xml, ns, names.Corner, string.Empty, look, header: true));
        AddBody(xml, ns, tablix, ColumnWidth, RowHeight, RdlItems.CellTextbox(xml, ns, names.Value, value, look, header: false));
        AddGroup("TablixColumnHierarchy", columns, RowHeight, names.Column);
        AddGroup("TablixRowHierarchy", rows, ColumnWidth, names.Row);
        AddFrame(xml, ns, tablix, dataSet, top, left, 2 * ColumnWidth, 2 * RowHeight);
        return tablix;

        void AddGroup(string hierarchy, (string Name, string Expression) by, double size, string textbox)
        {
            XmlElement member = Add(Add(Add(tablix, hierarchy), "TablixMembers"), "TablixMember");
            XmlElement group = Add(member, "Group");
            group.SetAttribute("Name", by.Name);
            Add(Add(group, "GroupExpressions"), "GroupExpression", by.Expression);
            XmlElement header = Add(member, "TablixHeader");
            Add(header, "Size", SizeText.Format(size, "in"));
            Add(header, "CellContents").AppendChild(RdlItems.CellTextbox(xml, ns, textbox, by.Expression, look, header: true));
        }
    }

    /// <summary>
    /// A new list, as Visual Studio's: one cell with an empty rectangle, repeated for each value of
    /// <paramref name="groupBy"/>, or for each row of data when it is empty.
    /// </summary>
    public static XmlElement BuildList(XmlDocument xml, string ns, string name, string dataSet, (string Name, string Expression) groupBy,
                                       string rectangle, double top, double left, double width, double height)
    {
        XmlElement Add(XmlElement parent, string child, string? text = null) => RdlItems.Add(xml, ns, parent, child, text);
        XmlElement tablix = xml.CreateElement("Tablix", ns);
        tablix.SetAttribute("Name", name);
        AddBody(xml, ns, tablix, width, height, RdlItems.CellRectangle(xml, ns, rectangle));
        Add(Add(Add(tablix, "TablixColumnHierarchy"), "TablixMembers"), "TablixMember");
        XmlElement group = Add(Add(Add(Add(tablix, "TablixRowHierarchy"), "TablixMembers"), "TablixMember"), "Group");
        group.SetAttribute("Name", groupBy.Name);
        if (groupBy.Expression.Length > 0) Add(Add(group, "GroupExpressions"), "GroupExpression", groupBy.Expression);
        AddFrame(xml, ns, tablix, dataSet, top, left, width, height);
        return tablix;
    }

    // A body of one column and one row, holding one item.
    private static void AddBody(XmlDocument xml, string ns, XmlElement tablix, double width, double height, XmlElement content)
    {
        XmlElement Add(XmlElement parent, string child, string? text = null) => RdlItems.Add(xml, ns, parent, child, text);
        XmlElement body = Add(tablix, "TablixBody");
        Add(Add(Add(body, "TablixColumns"), "TablixColumn"), "Width", SizeText.Format(width, "in"));
        XmlElement row = Add(Add(body, "TablixRows"), "TablixRow");
        Add(row, "Height", SizeText.Format(height, "in"));
        Add(Add(Add(row, "TablixCells"), "TablixCell"), "CellContents").AppendChild(content);
    }

    // What ends a tablix: its dataset, its place and size, no border.
    private static void AddFrame(XmlDocument xml, string ns, XmlElement tablix, string dataSet, double top, double left, double width, double height)
    {
        XmlElement Add(XmlElement parent, string child, string? text = null) => RdlItems.Add(xml, ns, parent, child, text);
        Add(tablix, "DataSetName", dataSet);
        Add(tablix, "Top", SizeText.Format(top, "in"));
        Add(tablix, "Left", SizeText.Format(left, "in"));
        Add(tablix, "Height", SizeText.Format(height, "in"));
        Add(tablix, "Width", SizeText.Format(width, "in"));
        Add(Add(Add(tablix, "Style"), "Border"), "Style", "None");
    }

    /// <summary>A new column's width and a row's height, in inches: Visual Studio's for a new table.</summary>
    public const double ColumnWidth = 1, RowHeight = 0.25;

    /// <summary>The table's width and height, in inches.</summary>
    public static (double Width, double Height) Size(int columns) => (columns * ColumnWidth, 2 * RowHeight);

    /// <summary>The <c>Tablix</c> element of <paramref name="spec"/>, in the namespace <paramref name="ns"/>.</summary>
    public static XmlElement Build(XmlDocument xml, string ns, TableSpec spec)
    {
        if (spec.Columns.Count == 0) throw new ArgumentException("A table has at least one column.", nameof(spec));
        XmlElement Add(XmlElement parent, string child, string? text = null) => RdlItems.Add(xml, ns, parent, child, text);
        static string Inches(double value) => SizeText.Format(value, "in");

        XmlElement tablix = xml.CreateElement("Tablix", ns);
        tablix.SetAttribute("Name", spec.Name);
        XmlElement body = Add(tablix, "TablixBody");
        XmlElement columns = Add(body, "TablixColumns");
        foreach (TableColumnSpec _ in spec.Columns) Add(Add(columns, "TablixColumn"), "Width", Inches(ColumnWidth));
        XmlElement rows = Add(body, "TablixRows");
        foreach (bool header in new[] { true, false })
        {
            XmlElement row = Add(rows, "TablixRow");
            Add(row, "Height", Inches(RowHeight));
            XmlElement cells = Add(row, "TablixCells");
            foreach (TableColumnSpec column in spec.Columns)
            {
                XmlElement textbox = header
                    ? RdlItems.CellTextbox(xml, ns, column.HeaderName, column.HeaderValue, spec.Look, header: true)
                    : RdlItems.CellTextbox(xml, ns, column.DetailName, $"=Fields!{column.Field}.Value", spec.Look, header: false);
                Add(Add(cells, "TablixCell"), "CellContents").AppendChild(textbox);
            }
        }

        XmlElement columnMembers = Add(Add(tablix, "TablixColumnHierarchy"), "TablixMembers");
        foreach (TableColumnSpec _ in spec.Columns) Add(columnMembers, "TablixMember");
        XmlElement rowMembers = Add(Add(tablix, "TablixRowHierarchy"), "TablixMembers");
        XmlElement headerMember = Add(rowMembers, "TablixMember");
        Add(headerMember, "KeepWithGroup", "After");
        Add(headerMember, "KeepTogether", "true");
        XmlElement details = Add(rowMembers, "TablixMember");
        XmlElement group = Add(details, "Group");
        group.SetAttribute("Name", spec.Name + "_Details_Group");
        Add(group, "DataElementName", "Detail");
        Add(Add(details, "TablixMembers"), "TablixMember");
        Add(details, "DataElementName", "Detail_Collection");
        Add(details, "DataElementOutput", "Output");
        Add(details, "KeepTogether", "true");

        (double width, double height) = Size(spec.Columns.Count);
        AddFrame(xml, ns, tablix, spec.DataSet, spec.Top, spec.Left, width, height);
        return tablix;
    }
}
