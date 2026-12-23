using System.Security;
using D365KnowledgeBase.Reports;

namespace D365SSRSTool.Tests;

/// <summary>Small RDL documents and AxReport files for tests: only what each test needs is written.</summary>
internal static class TestRdl
{
    /// <summary>A 2016 report: datasets (XML), body items (XML), body height 4in, width 6.5in, optional header items.</summary>
    public static string Report2016(string dataSets, string bodyItems, string? headerItems = null, string? parameters = null) =>
        $"<?xml version=\"1.0\" encoding=\"utf-8\"?><Report xmlns:rd=\"{RdlNamespaces.ReportDesigner}\" xmlns=\"{RdlNamespaces.Rdl2016}\">" +
        $"<DataSets>{dataSets}</DataSets><ReportSections><ReportSection>" +
        $"<Body><ReportItems>{bodyItems}</ReportItems><Height>4in</Height></Body><Width>6.5in</Width><Page>" +
        (headerItems is null ? string.Empty : $"<PageHeader><Height>1in</Height><ReportItems>{headerItems}</ReportItems></PageHeader>") +
        "</Page></ReportSection></ReportSections>" +
        (parameters is null ? string.Empty : $"<ReportParameters>{parameters}</ReportParameters>") +
        "</Report>";

    public static string DataSet(string name, params string[] fields) =>
        $"<DataSet Name=\"{name}\"><Query><DataSourceName>Src</DataSourceName><CommandText>{name}</CommandText></Query><Fields>" +
        string.Concat(fields.Select(f => $"<Field Name=\"{f}\"><DataField>{f}</DataField><rd:TypeName>System.String</rd:TypeName></Field>")) +
        "</Fields></DataSet>";

    public static string Parameter(string name) => $"<ReportParameter Name=\"{name}\"><DataType>String</DataType></ReportParameter>";

    /// <summary>A textbox with one run; position elements only when given.</summary>
    public static string Textbox(string name, string value, string? top = null, string? left = null, string? width = null, string? height = null,
                                 string runStyle = "", string boxStyle = "") =>
        $"<Textbox Name=\"{name}\"><Paragraphs><Paragraph><TextRuns><TextRun><Value>{SecurityElement.Escape(value)}</Value>" +
        $"<Style>{runStyle}</Style></TextRun></TextRuns><Style /></Paragraph></Paragraphs><Style>{boxStyle}</Style>" +
        Position(top, left, width, height) + "</Textbox>";

    public static string Position(string? top, string? left, string? width, string? height) =>
        (top is null ? string.Empty : $"<Top>{top}</Top>") + (left is null ? string.Empty : $"<Left>{left}</Left>") +
        (height is null ? string.Empty : $"<Height>{height}</Height>") + (width is null ? string.Empty : $"<Width>{width}</Width>");

    /// <summary>
    /// A tablix on <paramref name="dataSet"/>: 2 columns (1in, 2in), a header row (0.25in, static, kept with the group)
    /// and a details row (0.3in), with a row header column of 0.75in holding <c>RowHead</c> (header row) and
    /// <c>GroupHead</c> (details). Header cell: <c>Head</c> spanning both columns. Detail cells: <c>A</c>, <c>B</c>.
    /// </summary>
    public static string Tablix(string name, string dataSet, string aValue, string bValue, string top = "0.5in", string left = "0.25in") =>
        $"<Tablix Name=\"{name}\"><TablixCorner><TablixCornerRows><TablixCornerRow><TablixCornerCell><CellContents>" +
        Textbox("Corner", "Corner") + "</CellContents></TablixCornerCell></TablixCornerRow></TablixCornerRows></TablixCorner>" +
        "<TablixBody><TablixColumns><TablixColumn><Width>1in</Width></TablixColumn><TablixColumn><Width>2in</Width></TablixColumn></TablixColumns>" +
        "<TablixRows>" +
        "<TablixRow><Height>0.25in</Height><TablixCells><TablixCell><CellContents>" + Textbox("Head", "Title") +
        "<ColSpan>2</ColSpan></CellContents></TablixCell><TablixCell /></TablixCells></TablixRow>" +
        "<TablixRow><Height>0.3in</Height><TablixCells><TablixCell><CellContents>" + Textbox("A", aValue) +
        "</CellContents></TablixCell><TablixCell><CellContents>" + Textbox("B", bValue) + "</CellContents></TablixCell></TablixCells></TablixRow>" +
        "</TablixRows></TablixBody>" +
        "<TablixColumnHierarchy><TablixMembers><TablixMember><TablixHeader><Size>0.2in</Size><CellContents>" + Textbox("ColHead", "Col") +
        "</CellContents></TablixHeader><TablixMembers><TablixMember /><TablixMember /></TablixMembers></TablixMember></TablixMembers></TablixColumnHierarchy>" +
        "<TablixRowHierarchy><TablixMembers>" +
        "<TablixMember><TablixHeader><Size>0.75in</Size><CellContents>" + Textbox("RowHead", "Row") + "</CellContents></TablixHeader>" +
        "<KeepWithGroup>After</KeepWithGroup></TablixMember>" +
        "<TablixMember><Group Name=\"Lines\"><GroupExpressions><GroupExpression>=Fields!Id.Value</GroupExpression></GroupExpressions></Group>" +
        "<TablixHeader><Size>0.75in</Size><CellContents>" + Textbox("GroupHead", "=Fields!Id.Value") + "</CellContents></TablixHeader></TablixMember>" +
        "</TablixMembers></TablixRowHierarchy>" +
        $"<DataSetName>{dataSet}</DataSetName>" + Position(top, left, "3.75in", "0.75in") + "</Tablix>";

    public static string Box(string name, string value, string boxStyle = "", string runStyle = "", string paragraphStyle = "") =>
        $"<Textbox Name=\"{name}\"><CanGrow>true</CanGrow><Paragraphs><Paragraph><TextRuns><TextRun><Value>{value}</Value><Style>{runStyle}</Style></TextRun></TextRuns>" +
        $"<Style>{paragraphStyle}</Style></Paragraph></Paragraphs><Style>{boxStyle}</Style></Textbox>";

    public static string Cell(string content, string? span = null) =>
        $"<TablixCell><CellContents>{content}{(span is null ? "" : $"<ColSpan>{span}</ColSpan>")}</CellContents></TablixCell>";

    /// <summary>
    /// A table as D365 reports have them: a header row kept with the details and repeated, a details group of two
    /// rows, the second starting with a cell over two columns.
    /// </summary>
    public static string LinesTable(string detailsMember =
        "<TablixMember><Group Name=\"Details\" /><TablixMembers><TablixMember /><TablixMember /></TablixMembers></TablixMember>",
        bool secondDetailRow = true) =>
        "<Tablix Name=\"Lines\"><TablixBody><TablixColumns>" +
        "<TablixColumn><Width>1in</Width></TablixColumn><TablixColumn><Width>1.5in</Width></TablixColumn><TablixColumn><Width>2in</Width></TablixColumn>" +
        "</TablixColumns><TablixRows>" +
        "<TablixRow><Height>0.25in</Height><TablixCells>" +
        Cell(Box("H1", "Item", "<Border><Style>None</Style></Border><BottomBorder><Style>Solid</Style></BottomBorder><BackgroundColor>=IIf(True, \"Gray\", \"White\")</BackgroundColor>", "<FontWeight>Bold</FontWeight>")) +
        Cell(Box("H2", "Name")) + Cell(Box("H3", "Amount", paragraphStyle: "<TextAlign>Right</TextAlign>")) +
        "</TablixCells></TablixRow>" +
        "<TablixRow><Height>0.2in</Height><TablixCells>" +
        Cell(Box("D1", "=Fields!Id.Value")) + Cell(Box("D2", "=Fields!Name.Value")) + Cell(Box("D3", "=Fields!Amount.Value", paragraphStyle: "<TextAlign>Right</TextAlign>")) +
        "</TablixCells></TablixRow>" +
        (secondDetailRow
            ? "<TablixRow><Height>0.2in</Height><TablixCells>" + Cell(Box("N1", "=Fields!Notes.Value"), "2") + "<TablixCell />" + Cell(Box("N3", "")) + "</TablixCells></TablixRow>"
            : string.Empty) +
        "</TablixRows></TablixBody>" +
        "<TablixColumnHierarchy><TablixMembers><TablixMember /><TablixMember /><TablixMember /></TablixMembers></TablixColumnHierarchy>" +
        "<TablixRowHierarchy><TablixMembers>" +
        "<TablixMember><KeepWithGroup>After</KeepWithGroup><RepeatOnNewPage>true</RepeatOnNewPage></TablixMember>" +
        detailsMember +
        "</TablixMembers></TablixRowHierarchy>" +
        $"<DataSetName>Lines</DataSetName><Top>0in</Top><Left>0in</Left><Height>{(secondDetailRow ? "0.65in" : "0.45in")}</Height><Width>4.5in</Width></Tablix>";

    /// <summary>
    /// A matrix M: a row group ByItem with a header, a static row under it, and a column group ByMonth with a header
    /// over three static columns, Qty, Note and Amount, each with a header of its own (a label for Qty). The static
    /// row's cell spans the three.
    /// </summary>
    public static string Matrix() =>
        "<Tablix Name=\"M\"><TablixCorner><TablixCornerRows>" +
        "<TablixCornerRow><TablixCornerCell><CellContents>" + Box("Corner1", "") + "</CellContents></TablixCornerCell></TablixCornerRow>" +
        "<TablixCornerRow><TablixCornerCell><CellContents>" + Box("Corner2", "Item") + "</CellContents></TablixCornerCell></TablixCornerRow>" +
        "</TablixCornerRows></TablixCorner><TablixBody><TablixColumns>" +
        "<TablixColumn><Width>1in</Width></TablixColumn><TablixColumn><Width>0.5in</Width></TablixColumn><TablixColumn><Width>1.5in</Width></TablixColumn>" +
        "</TablixColumns><TablixRows><TablixRow><Height>0.2in</Height><TablixCells>" +
        Cell(Box("Qty", "=Sum(Fields!Qty.Value)")) + Cell(Box("Note", "=Fields!Item.Value")) + Cell(Box("Amount", "=Fields!Amount.Value")) +
        "</TablixCells></TablixRow><TablixRow><Height>0.2in</Height><TablixCells>" + Cell(Box("Foot", "Rows"), "3") + "<TablixCell /><TablixCell />" +
        "</TablixCells></TablixRow></TablixRows></TablixBody>" +
        "<TablixColumnHierarchy><TablixMembers><TablixMember><Group Name=\"ByMonth\"><GroupExpressions><GroupExpression>=Fields!Month.Value</GroupExpression></GroupExpressions></Group>" +
        "<TablixHeader><Size>0.25in</Size><CellContents>" + Box("Month", "=Fields!Month.Value") + "</CellContents></TablixHeader><TablixMembers>" +
        string.Concat(new[] { "Qty", "Note", "Amount" }.Select(h => "<TablixMember><TablixHeader><Size>0.25in</Size><CellContents>" + Box(h + "Head", h == "Qty" ? "=LABELS!@SYS8" : h) + "</CellContents></TablixHeader></TablixMember>")) +
        "</TablixMembers></TablixMember></TablixMembers></TablixColumnHierarchy>" +
        "<TablixRowHierarchy><TablixMembers>" +
        "<TablixMember><Group Name=\"ByItem\"><GroupExpressions><GroupExpression>=Fields!Item.Value</GroupExpression></GroupExpressions></Group>" +
        "<TablixHeader><Size>1in</Size><CellContents>" + Box("Item", "=Fields!Item.Value") + "</CellContents></TablixHeader></TablixMember>" +
        "<TablixMember><TablixHeader><Size>1in</Size><CellContents>" + Box("FootHead", "Foot") + "</CellContents></TablixHeader></TablixMember>" +
        "</TablixMembers></TablixRowHierarchy>" +
        "<DataSetName>Lines</DataSetName><Top>0in</Top><Left>0in</Left><Height>0.9in</Height><Width>4in</Width></Tablix>";

    /// <summary>An AxReport file with the given designs (name and RDL text; null text: an auto design), no dataset or parameter.</summary>
    public static string AxReport(string name, params (string Name, string? Text)[] designs) =>
        AxReportWith(name, string.Empty, string.Empty, designs);

    /// <summary>
    /// An AxReport file with datasets (<see cref="AxDataSet"/>) and parameters (<see cref="AxParameter"/>,
    /// <see cref="AxParameterGroup"/>) of the report element, and the given designs.
    /// </summary>
    public static string AxReportWith(string name, string dataSets, string parameters, params (string Name, string? Text)[] designs) =>
        "<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n<AxReport xmlns:i=\"http://www.w3.org/2001/XMLSchema-instance\" xmlns=\"Microsoft.Dynamics.AX.Metadata.V2\">\r\n" +
        $"\t<Name>{name}</Name>\r\n\t<DataMethods i:nil=\"true\" />\r\n\t<DataSets>{dataSets}</DataSets>\r\n" +
        $"\t<DefaultParameterGroup><Name xmlns=\"\">Parameters</Name><ReportParameterBases xmlns=\"\">{parameters}</ReportParameterBases></DefaultParameterGroup>\r\n\t<Designs>\r\n" +
        string.Concat(designs.Select(d => d.Text is null
            ? $"\t\t<AxReportDesign xmlns=\"\" i:type=\"AxReportAutoDesign\"><Name>{d.Name}</Name></AxReportDesign>\r\n"
            : $"\t\t<AxReportDesign xmlns=\"\" i:type=\"AxReportPrecisionDesign\"><Name>{d.Name}</Name><Text>{SecurityElement.Escape(d.Text)}</Text></AxReportDesign>\r\n")) +
        "\t</Designs>\r\n\t<EmbeddedImages />\r\n</AxReport>";

    /// <summary>A report-provider dataset of the report element; a field "Name:System.Double" has a type, "Name" none, "Name()" is calculated.</summary>
    public static string AxDataSet(string name, params string[] fields) =>
        $"<AxReportDataSet xmlns=\"\"><Name>{name}</Name><DataSourceType>ReportDataProvider</DataSourceType><Query>SELECT * FROM Dp.{name}Tmp</Query><FieldGroups /><Fields>" +
        string.Concat(fields.Select(f =>
        {
            string[] parts = f.Split(':');
            string fieldName = parts[0].TrimEnd('(', ')');
            bool calculated = parts[0].EndsWith("()", StringComparison.Ordinal);
            return (calculated ? "<AxReportDataSetField xmlns=\"\" i:type=\"AxReportDataSetCalculatedField\">" : "<AxReportDataSetField>") +
                   $"<Name>{fieldName}</Name><Alias>{name}Tmp.1.{parts[0]}</Alias><Caption>@SYS1</Caption>" +
                   (parts.Length > 1 ? $"<DataType>{parts[1]}</DataType>" : string.Empty) +
                   "<DisplayWidth>Auto</DisplayWidth><UserDefined>false</UserDefined></AxReportDataSetField>";
        })) +
        "</Fields><Parameters><AxReportDataSetParameter><Name>AX_PartitionKey</Name><Alias>AX_PartitionKey</Alias><DataType>System.String</DataType>" +
        "<Parameter>AX_PartitionKey</Parameter></AxReportDataSetParameter></Parameters></AxReportDataSet>";

    /// <summary>A parameter of the report element; null type: written without <c>DataType</c>.</summary>
    public static string AxParameter(string name, string? dataType = null, bool hidden = false) =>
        $"<AxReportParameterBase xmlns=\"\" i:type=\"AxReportParameter\"><Name>{name}</Name><AllowBlank>true</AllowBlank>" +
        (dataType is null ? string.Empty : $"<DataType>{dataType}</DataType>") +
        (hidden ? "<UserVisibility>Hidden</UserVisibility>" : "<PromptString>@SYS2</PromptString>") + "<DefaultValue /><Values /></AxReportParameterBase>";

    public static string AxParameterGroup(string name, params string[] parameters) =>
        $"<AxReportParameterBase xmlns=\"\" i:type=\"AxReportParameterGroup\"><Name>{name}</Name><Caption>@SYS3</Caption>" +
        $"<ReportParameterBases>{string.Concat(parameters)}</ReportParameterBases></AxReportParameterBase>";
}
