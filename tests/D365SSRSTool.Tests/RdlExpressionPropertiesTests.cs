using D365KnowledgeBase.Reports;

namespace D365SSRSTool.Tests;

/// <summary>Which properties take an expression, by item, group and band, in the design's schema.</summary>
public sealed class RdlExpressionPropertiesTests
{
    private static readonly string Report = TestRdl.Report2016(TestRdl.DataSet("Lines", "Id"),
        TestRdl.LinesTable() + "<Rectangle Name=\"Box\" /><Line Name=\"Rule\" /><Image Name=\"Logo\"><Value>x</Value></Image>");

    private static RdlDocument Parse(string ns) => RdlDocument.Parse(Report.Replace(RdlNamespaces.Rdl2016, ns, StringComparison.Ordinal));

    private static List<string> Names(IEnumerable<RdlExpressionProperty> properties) => [.. properties.Select(p => p.ToString())];

    private static List<string> Of(RdlDocument document, string item) => Names(RdlExpressionProperties.Of(document.FindItem(item)));

    [Fact]
    public void Each_kind_of_item_has_its_own()
    {
        RdlDocument document = Parse(RdlNamespaces.Rdl2016);
        Assert.Contains("Font/FontSize", Of(document, "H1"));
        Assert.Contains("Paragraph/TextAlign", Of(document, "H1"));
        Assert.Contains("Border/TopBorder Color", Of(document, "H1"));
        Assert.Contains("Text/NoRowsMessage", Of(document, "Lines"));
        Assert.Contains("Style/PaddingLeft", Of(document, "Logo"));
        Assert.DoesNotContain("Style/PaddingLeft", Of(document, "Box"));
        Assert.Equal(["Border/Border Style", "Border/Border Color", "Border/Border Width", "Visibility/Hidden", "Other/ToolTip", "Other/Bookmark", "Other/DocumentMapLabel"], Of(document, "Rule"));

        RdlExpressionProperty size = RdlExpressionProperties.Of(document.FindItem("H1")).Single(p => p.Name == "FontSize");
        Assert.Equal(("Style/FontSize", "10pt", true, false), (size.Path, size.Default, size.IsSize, size.IsRequired));
        Assert.Null(size.Find(size.Owners[0]));
        RdlExpressionProperty weight = RdlExpressionProperties.Of(document.FindItem("H1")).Single(p => p.Name == "FontWeight");
        Assert.Equal("Bold", weight.Find(weight.Owners[0]).InnerText);
        Assert.Equal(16, RdlExpressionProperties.OfBand(document.Sections[0].Body).Count);
    }

    [Fact]
    public void A_group_has_what_is_written_once_in_it_and_a_static_member_its_visibility()
    {
        IReadOnlyList<RdlTablixMember> rows = Parse(RdlNamespaces.Rdl2016).FindItem("Lines").AsTablix().RowMembers;
        Assert.Equal(["Visibility/Hidden"], Names(RdlExpressionProperties.Of(rows[0])));
        Assert.Equal(["Visibility/Hidden", "Group/PageName", "Group/DocumentMapLabel", "Group/Parent"], Names(RdlExpressionProperties.Of(rows[1])));
    }

    [Fact]
    public void Only_what_the_schema_of_the_design_has()
    {
        // 2008: the body directly under Report; no PageName yet, on a rectangle, a tablix or a group.
        RdlDocument r2008 = RdlDocument.Parse($"<Report xmlns=\"{RdlNamespaces.Rdl2008}\"><Body><ReportItems>{TestRdl.LinesTable()}<Rectangle Name=\"Box\" /></ReportItems><Height>1in</Height></Body><Width>5in</Width></Report>");
        Assert.Equal(RdlSchemaVersion.Rdl2008, r2008.Version);
        Assert.Contains("Other/ToolTip", Of(r2008, "Box"));
        Assert.DoesNotContain("Other/PageName", Of(r2008, "Box"));
        Assert.DoesNotContain("Other/PageName", Of(r2008, "Lines"));
        Assert.Equal(["Visibility/Hidden", "Group/DocumentMapLabel", "Group/Parent"], Names(RdlExpressionProperties.Of(r2008.FindItem("Lines").AsTablix().RowMembers[1])));
        Assert.Contains("Other/PageName", Of(Parse(RdlNamespaces.Rdl2010), "Box"));
    }
}
