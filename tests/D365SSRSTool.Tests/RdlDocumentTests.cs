using D365KnowledgeBase.Reports;

namespace D365SSRSTool.Tests;

/// <summary>D365KnowledgeBase.Reports: reading a report definition, walking it, and writing it back unchanged.</summary>
public sealed class RdlDocumentTests
{
    private const string Declaration = "<?xml version=\"1.0\" encoding=\"utf-8\"?>";

    /// <summary>A 2016 design as shipped designs are written: CRLF everywhere, in values too.</summary>
    private static readonly string Report2016 = string.Join("\r\n",
        Declaration,
        $"<Report xmlns:rd=\"{RdlNamespaces.ReportDesigner}\" xmlns=\"{RdlNamespaces.Rdl2016}\">",
        "  <DataSets>",
        "    <DataSet Name=\"Lines\">",
        "      <Query><DataSourceName>Src</DataSourceName><CommandText>Report.Lines</CommandText></Query>",
        "      <Fields>",
        "        <Field Name=\"ItemId\"><DataField>ItemId</DataField><rd:TypeName>System.String</rd:TypeName></Field>",
        "        <Field Name=\"Qty\"><DataField>Qty</DataField><rd:TypeName>System.Double</rd:TypeName></Field>",
        "      </Fields>",
        "    </DataSet>",
        "  </DataSets>",
        "  <ReportSections>",
        "    <ReportSection>",
        "      <Body>",
        "        <ReportItems>",
        "          <Tablix Name=\"Grid\">",
        "            <TablixBody>",
        "              <TablixColumns><TablixColumn><Width>1.5in</Width></TablixColumn><TablixColumn><Width>1in</Width></TablixColumn></TablixColumns>",
        "              <TablixRows>",
        "                <TablixRow><Height>0.25in</Height><TablixCells>",
        "                  <TablixCell><CellContents><Textbox Name=\"Header\"><Value>=Labels!@SYS7149</Value></Textbox><ColSpan>2</ColSpan></CellContents></TablixCell>",
        "                  <TablixCell />",
        "                </TablixCells></TablixRow>",
        "                <TablixRow><Height>0.25in</Height><TablixCells>",
        "                  <TablixCell><CellContents><Textbox Name=\"ItemCell\"><Value>=Fields!ItemId.Value</Value></Textbox></CellContents></TablixCell>",
        "                  <TablixCell><CellContents><Textbox Name=\"QtyCell\"><Value>=Fields!Qty.Value</Value><Visibility><Hidden>=Fields!Qty.Value = 0</Hidden></Visibility></Textbox></CellContents></TablixCell>",
        "                </TablixCells></TablixRow>",
        "              </TablixRows>",
        "            </TablixBody>",
        "            <TablixColumnHierarchy><TablixMembers><TablixMember /><TablixMember /></TablixMembers></TablixColumnHierarchy>",
        "            <TablixRowHierarchy><TablixMembers>",
        "              <TablixMember><KeepWithGroup>After</KeepWithGroup></TablixMember>",
        "              <TablixMember><Group Name=\"Details\" /></TablixMember>",
        "            </TablixMembers></TablixRowHierarchy>",
        "            <DataSetName>Lines</DataSetName>",
        "            <Top>0.5in</Top><Left>0.25in</Left><Height>0.5in</Height><Width>2.5in</Width>",
        "          </Tablix>",
        "          <Rectangle Name=\"Box\">",
        "            <ReportItems><Textbox Name=\"Note\"><Value>Line one\r\nline two</Value><ZIndex>2</ZIndex></Textbox></ReportItems>",
        "            <Top>1.2cm</Top>",
        "          </Rectangle>",
        "        </ReportItems>",
        "        <Height>3in</Height>",
        "      </Body>",
        "      <Width>6.5in</Width>",
        "      <Page>",
        "        <PageHeader><ReportItems><Textbox Name=\"PageNo\"><Value>=Globals!PageNumber</Value></Textbox></ReportItems></PageHeader>",
        "        <PageHeight>11in</PageHeight><PageWidth>8.5in</PageWidth>",
        "      </Page>",
        "    </ReportSection>",
        "  </ReportSections>",
        "  <ReportParameters><ReportParameter Name=\"Company\"><DataType>String</DataType><Hidden>true</Hidden></ReportParameter></ReportParameters>",
        "</Report>");

    private static readonly string Report2008 = Declaration +
        $"<Report xmlns=\"{RdlNamespaces.Rdl2008}\"><Body><ReportItems><Textbox Name=\"T\"><Value>x</Value></Textbox></ReportItems>" +
        "<Height>2in</Height></Body><Width>6.5in</Width><Page><PageHeader><ReportItems><Textbox Name=\"PageNo\"><Value>1</Value></Textbox></ReportItems>" +
        "<Height>1in</Height></PageHeader><PageHeight>11in</PageHeight></Page></Report>";

    [Fact]
    public void An_unchanged_document_writes_back_the_text_it_was_read_from()
    {
        RdlDocument document = RdlDocument.Parse(Report2016);

        Assert.False(document.IsModified);
        Assert.Equal(Report2016, document.ToText());
    }

    [Fact]
    public void Line_breaks_inside_values_are_kept_as_written()
    {
        RdlDocument document = RdlDocument.Parse(Report2016);

        Assert.Equal("Line one\r\nline two", document.FindItem("Note")!.Element["Value", RdlNamespaces.Rdl2016]!.InnerText);
    }

    [Fact]
    public void Whitespace_before_the_xml_declaration_is_kept_aside_and_written_back()
    {
        string text = "\r\n  " + Report2008;

        RdlDocument document = RdlDocument.Parse(text);

        Assert.Equal("\r\n  ", document.LeadingText);
        Assert.Equal(text, document.ToText());
    }

    [Fact]
    public void An_html_escaped_design_is_read_and_written_back_as_xml()
    {
        string escaped = Report2008.Replace("<", "&lt;").Replace(">", "&gt;");

        RdlDocument document = RdlDocument.Parse(escaped);

        Assert.True(document.WasHtmlEscaped);
        Assert.Equal(Report2008, document.ToText());
    }

    [Fact]
    public void A_change_marks_the_document_modified_and_is_written()
    {
        RdlDocument document = RdlDocument.Parse(Report2008);

        document.FindItem("T")!.Element["Value", RdlNamespaces.Rdl2008]!.InnerText = "y";

        Assert.True(document.IsModified);
        Assert.Contains("<Value>y</Value>", document.ToText());
    }

    [Fact]
    public void Text_that_is_not_xml_is_refused_with_the_reason()
    {
        Assert.False(RdlDocument.TryParse("<Report><Body></Report>", out _, out string? error));
        Assert.False(string.IsNullOrEmpty(error));
    }

    [Theory]
    [InlineData(RdlNamespaces.Rdl2005, RdlSchemaVersion.Rdl2005)]
    [InlineData(RdlNamespaces.Rdl2008, RdlSchemaVersion.Rdl2008)]
    [InlineData(RdlNamespaces.Rdl2010, RdlSchemaVersion.Rdl2010)]
    [InlineData(RdlNamespaces.Rdl2016, RdlSchemaVersion.Rdl2016)]
    [InlineData("urn:other", RdlSchemaVersion.Unknown)]
    public void The_schema_version_comes_from_the_namespace(string ns, RdlSchemaVersion version)
    {
        Assert.Equal(version, RdlDocument.Parse($"<Report xmlns=\"{ns}\" />").Version);
    }

    [Fact]
    public void Before_2010_the_report_itself_is_the_one_section()
    {
        RdlDocument document = RdlDocument.Parse(Report2008);

        RdlSection section = Assert.Single(document.Sections);
        Assert.Same(document.Root, section.Element);
        Assert.Equal("6.5in", section.Width);
        Assert.Equal(("11in", "1in"), (section.PageHeight, section.PageHeaderHeight));
        Assert.Equal(new[] { ("PageNo", RdlArea.PageHeader), ("T", RdlArea.Body) }, section.Items.Select(i => (i.Name, i.Area)));

        // 2005 has no Page element: its page setup and bands are the report's own.
        string page = document.Root["Page", RdlNamespaces.Rdl2008]!.InnerXml.Replace($" xmlns=\"{RdlNamespaces.Rdl2008}\"", "");
        RdlSection older = Assert.Single(RdlDocument.Parse($"<Report xmlns=\"{RdlNamespaces.Rdl2005}\"><Body /><Width>6in</Width>{page}</Report>").Sections);
        Assert.Same(older.Element, older.Page);
        Assert.Equal(("11in", "1in"), (older.PageHeight, older.PageHeaderHeight));
    }

    [Fact]
    public void From_2010_on_each_ReportSection_is_a_section_with_its_page()
    {
        RdlSection section = Assert.Single(RdlDocument.Parse(Report2016).Sections);

        Assert.Equal("6.5in", section.Width);
        Assert.Equal("3in", section.BodyHeight);
        Assert.Equal("8.5in", section.PageWidth);
        Assert.Equal(new[] { "PageNo", "Grid", "Box" }, section.Items.Select(i => i.Name));
        Assert.Equal(new[] { RdlArea.PageHeader, RdlArea.Body, RdlArea.Body }, section.Items.Select(i => i.Area));
    }

    [Fact]
    public void All_items_lists_parents_before_their_children_in_every_area()
    {
        RdlDocument document = RdlDocument.Parse(Report2016);

        Assert.Equal(new[] { "PageNo", "Grid", "Header", "ItemCell", "QtyCell", "Box", "Note" }, document.AllItems().Select(i => i.Name));
        Assert.Equal("Box", document.FindItem("note")!.Parent!.Name);
    }

    [Fact]
    public void An_item_gives_its_place_and_size_as_written_and_in_inches()
    {
        RdlDocument document = RdlDocument.Parse(Report2016);
        RdlReportItem grid = document.FindItem("Grid")!;
        RdlReportItem box = document.FindItem("Box")!;

        Assert.Equal("Tablix", grid.Kind);
        Assert.Equal("0.5in", grid.Top);
        Assert.Equal(2.5, grid.WidthInches);
        Assert.Equal(1.2 / 2.54, box.TopInches, 6);
        Assert.Equal(0, box.LeftInches);
        Assert.Equal(2, document.FindItem("Note")!.ZIndex);
    }

    [Fact]
    public void Items_in_a_data_region_use_its_dataset()
    {
        RdlDocument document = RdlDocument.Parse(Report2016);

        Assert.True(document.FindItem("Grid")!.IsDataRegion);
        Assert.Equal("Lines", document.FindItem("QtyCell")!.DataSetName);
        Assert.Null(document.FindItem("Note")!.DataSetName);
    }

    [Fact]
    public void A_tablix_gives_its_grid_and_its_member_hierarchies()
    {
        RdlTablix tablix = RdlDocument.Parse(Report2016).FindItem("Grid")!.AsTablix()!;

        Assert.Equal(new[] { "1.5in", "1in" }, tablix.ColumnWidths);
        Assert.Equal(new[] { "0.25in", "0.25in" }, tablix.RowHeights);

        IReadOnlyList<IReadOnlyList<RdlTablixCell>> rows = tablix.Rows;
        Assert.Equal(2, rows[0][0].ColSpan);
        Assert.Equal("Header", rows[0][0].Content!.Name);
        Assert.Null(rows[0][1].Content);
        Assert.Equal("QtyCell", rows[1][1].Content!.Name);
        Assert.Equal((1, 1), (rows[1][1].Row, rows[1][1].Column));

        Assert.Equal(2, tablix.ColumnLeaves.Count);
        Assert.Equal(new[] { true, false }, tablix.RowLeaves.Select(m => m.IsStatic));
        Assert.Equal("After", tablix.RowMembers[0].KeepWithGroup);
        Assert.Equal("Details", tablix.RowMembers[1].GroupName);
        Assert.Empty(tablix.RowMembers[1].GroupExpressions);
    }

    [Fact]
    public void Only_a_tablix_has_a_tablix_view()
    {
        Assert.Null(RdlDocument.Parse(Report2016).FindItem("Box")!.AsTablix());
    }

    [Fact]
    public void Datasets_fields_and_parameters_are_read()
    {
        RdlDocument document = RdlDocument.Parse(Report2016);

        RdlDataSet lines = Assert.Single(document.DataSets);
        Assert.Equal("Lines", lines.Name);
        Assert.Equal("Report.Lines", lines.CommandText);
        Assert.Equal(new[] { "ItemId:System.String", "Qty:System.Double" }, lines.Fields.Select(f => f.Name + ":" + f.TypeName));

        RdlParameter company = Assert.Single(document.Parameters);
        Assert.Equal("Company", company.Name);
        Assert.Equal("String", company.DataType);
        Assert.True(company.Hidden);
    }

    [Fact]
    public void Expressions_are_listed_with_their_item_property_and_dataset()
    {
        List<RdlExpressionUse> uses = RdlDocument.Parse(Report2016).Expressions().ToList();

        Assert.Equal(new[]
        {
            "Header/Value: =Labels!@SYS7149",
            "ItemCell/Value: =Fields!ItemId.Value",
            "QtyCell/Value: =Fields!Qty.Value",
            "QtyCell/Visibility/Hidden: =Fields!Qty.Value = 0",
            "PageNo/Value: =Globals!PageNumber",
        }, uses.Select(u => u.ToString()));
        Assert.Equal("Lines", uses[2].DataSetName);
        Assert.Equal("Fields!Qty.Value", Assert.Single(uses[3].References).ToString());
    }
}
