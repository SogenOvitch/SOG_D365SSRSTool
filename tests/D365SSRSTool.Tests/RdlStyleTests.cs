using D365KnowledgeBase.Reports;

namespace D365SSRSTool.Tests;

/// <summary>D365KnowledgeBase.Reports: styles, borders and text runs as RDL defines them.</summary>
public sealed class RdlStyleTests
{
    private static RdlReportItem Item(string bodyItems) =>
        RdlDocument.Parse(TestRdl.Report2016(string.Empty, bodyItems)).AllItems().First();

    [Fact]
    public void Absent_properties_take_the_rdl_defaults()
    {
        RdlStyle style = Item(TestRdl.Textbox("T", "x")).TextRuns[0].Style;

        Assert.Equal("Arial", style.FontFamily);
        Assert.Equal("10pt", style.FontSize);
        Assert.Equal("Normal", style.FontWeight);
        Assert.Equal("Black", style.Color);
        Assert.Equal("Transparent", Item(TestRdl.Textbox("T", "x")).Style.BackgroundColor);
        Assert.Null(style.Format);
    }

    [Fact]
    public void A_property_set_by_an_expression_takes_its_default_and_keeps_the_expression_raw()
    {
        RdlStyle style = Item(TestRdl.Textbox("T", "x", runStyle: "<FontWeight>=IIf(true, \"Bold\", \"Normal\")</FontWeight><FontSize>14pt</FontSize>"))
            .TextRuns[0].Style;

        Assert.Equal("Normal", style.FontWeight);
        Assert.True(style.IsExpression("FontWeight"));
        Assert.StartsWith("=IIf", style.Raw("FontWeight"));
        Assert.Equal("14pt", style.FontSize);
    }

    [Fact]
    public void A_side_border_overrides_the_default_border_part_by_part()
    {
        RdlStyle style = Item(TestRdl.Textbox("T", "x",
            boxStyle: "<Border><Style>Solid</Style><Color>Gray</Color></Border><TopBorder><Width>2pt</Width></TopBorder><BottomBorder><Style>None</Style></BottomBorder>"))
            .Style;

        Assert.Equal("Solid Gray 2pt", style.Border(RdlSide.Top).ToString());
        Assert.False(style.Border(RdlSide.Bottom).IsVisible);
        Assert.Equal("Solid Gray 1pt", style.Border(RdlSide.Left).ToString());
    }

    [Fact]
    public void Without_any_border_setting_no_side_is_visible()
    {
        Assert.False(Item(TestRdl.Textbox("T", "x")).Style.Border(RdlSide.Top).IsVisible);
    }

    [Fact]
    public void The_2005_schema_borders_and_value_are_read_too()
    {
        RdlDocument document = RdlDocument.Parse(
            $"<Report xmlns=\"{RdlNamespaces.Rdl2005}\"><Body><ReportItems><Textbox Name=\"T\"><Value>Old</Value><Style>" +
            "<BorderStyle><Default>Solid</Default><Top>Double</Top></BorderStyle><BorderColor><Default>Red</Default></BorderColor>" +
            "<FontWeight>700</FontWeight></Style></Textbox></ReportItems><Height>1in</Height></Body><Width>6in</Width></Report>");
        RdlReportItem textbox = document.AllItems().Single();

        Assert.Equal("Double Red 1pt", textbox.Style.Border(RdlSide.Top).ToString());
        Assert.Equal("Solid Red 1pt", textbox.Style.Border(RdlSide.Left).ToString());
        RdlTextRun run = Assert.Single(textbox.TextRuns);
        Assert.Equal("Old", run.Value);
        Assert.Equal("700", run.Style.FontWeight);
    }

    [Fact]
    public void Text_runs_are_listed_paragraph_by_paragraph_with_their_own_style()
    {
        RdlReportItem textbox = Item(
            "<Textbox Name=\"T\"><Paragraphs>" +
            "<Paragraph><TextRuns><TextRun><Value>Total: </Value><Style><FontWeight>Bold</FontWeight></Style></TextRun>" +
            "<TextRun><Value>=Sum(Fields!A.Value)</Value><Style /></TextRun></TextRuns><Style><TextAlign>Right</TextAlign></Style></Paragraph>" +
            "<Paragraph><TextRuns><TextRun><Value>Second</Value><Style /></TextRun></TextRuns><Style /></Paragraph>" +
            "</Paragraphs></Textbox>");

        Assert.Equal(new[] { "Total: |0|Bold|Right", "=Sum(Fields!A.Value)|0|Normal|Right", "Second|1|Normal|General" },
                     textbox.TextRuns.Select(r => $"{r.Value}|{r.Paragraph}|{r.Style.FontWeight}|{r.ParagraphStyle.TextAlign}"));
    }

    [Fact]
    public void Other_items_have_no_text_runs()
    {
        Assert.Empty(Item("<Rectangle Name=\"R\"><ReportItems /></Rectangle>").TextRuns);
    }


    [Fact]
    public void The_constants_of_a_property_are_listed_and_any_text_has_none()
    {
        Assert.Equal(["General", "Left", "Center", "Right"], RdlStyle.ValuesOf("TextAlign"));
        Assert.Contains("DashDot", RdlStyle.ValuesOf("BorderStyle"));
        Assert.Null(RdlStyle.ValuesOf("Color"));

        RdlExpressionProperty Of(string path) => RdlExpressionProperties.Of(Item("<Textbox Name=\"T\"><Paragraphs><Paragraph><TextRuns><TextRun><Value>x</Value><Style /></TextRun></TextRuns><Style /></Paragraph></Paragraphs></Textbox>"))
            .First(p => p.Path.EndsWith(path, StringComparison.Ordinal));
        Assert.Equal(["None", "HTML"], Of("MarkupType").Values);
        Assert.Equal(["true", "false"], Of("Hidden").Values);
        Assert.Equal(["Top", "Middle", "Bottom"], Of("VerticalAlign").Values);
        Assert.Null(Of("FontFamily").Values);
    }
}
