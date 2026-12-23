using D365KnowledgeBase.Reports;
using D365SSRSTool.Core.Design;

namespace D365SSRSTool.Tests;

/// <summary>Where the viewer draws each part of a design, in inches.</summary>
public sealed class DesignLayoutTests
{
    private static DesignLayout Lay(string dataSets, string body, string? header = null) =>
        DesignLayout.Build(RdlDocument.Parse(TestRdl.Report2016(dataSets, body, headerItems: header)).Sections[0]);

    private static LayoutRect At(DesignLayout layout, string item) => layout.Boxes.Single(b => b.Item.Name == item).Rect;

    private static void Equal(LayoutRect expected, LayoutRect actual)
    {
        Assert.Equal(expected.X, actual.X, 6);
        Assert.Equal(expected.Y, actual.Y, 6);
        Assert.Equal(expected.Width, actual.Width, 6);
        Assert.Equal(expected.Height, actual.Height, 6);
    }

    [Fact]
    public void Bands_stack_header_body_and_footer_and_items_sit_in_their_band()
    {
        DesignLayout layout = Lay(string.Empty, TestRdl.Textbox("B", "body", "0.5in", "1in", "2in", "0.25in"),
                                  header: TestRdl.Textbox("H", "head", "0.1in", "0in", "1in", "0.2in"));

        Assert.Equal(new[] { "Page header", "Body" }, layout.Bands.Select(b => b.Title));
        Equal(new LayoutRect(0, 1, 6.5, 4), layout.Bands[1].Rect);
        Equal(new LayoutRect(0, 0.1, 1, 0.2), At(layout, "H"));
        Equal(new LayoutRect(1, 1.5, 2, 0.25), At(layout, "B"));
        Assert.Equal(5, layout.Height);
    }

    [Fact]
    public void Items_in_a_rectangle_are_placed_from_its_corner()
    {
        DesignLayout layout = Lay(string.Empty,
            "<Rectangle Name=\"Box\"><ReportItems>" + TestRdl.Textbox("Inner", "x", "0.25in", "0.5in", "1in", "0.25in") +
            "</ReportItems>" + TestRdl.Position("1in", "2cm", "3in", "1in") + "</Rectangle>");

        Equal(new LayoutRect(2 / 2.54 + 0.5, 1.25, 1, 0.25), At(layout, "Inner"));
        Assert.Equal(new[] { "Box", "Inner" }, layout.Boxes.Select(b => b.Item.Name));
    }

    [Fact]
    public void A_tablix_lays_out_corner_headers_and_cells_from_its_columns_and_rows()
    {
        DesignLayout layout = Lay(TestRdl.DataSet("Lines", "Id"), TestRdl.Tablix("Grid", "Lines", "a", "b"));

        Equal(new LayoutRect(0.25, 0.5, 3.75, 0.75), At(layout, "Grid"));
        Equal(new LayoutRect(0.25, 0.5, 0.75, 0.2), At(layout, "Corner"));
        Equal(new LayoutRect(1, 0.5, 3, 0.2), At(layout, "ColHead"));
        Equal(new LayoutRect(0.25, 0.7, 0.75, 0.25), At(layout, "RowHead"));
        Equal(new LayoutRect(0.25, 0.95, 0.75, 0.3), At(layout, "GroupHead"));
        Equal(new LayoutRect(1, 0.7, 3, 0.25), At(layout, "Head"));          // spans both columns
        Equal(new LayoutRect(1, 0.95, 1, 0.3), At(layout, "A"));
        Equal(new LayoutRect(2, 0.95, 2, 0.3), At(layout, "B"));
        Assert.All(layout.Boxes.Where(b => b.Item.Name != "Grid"), b => Assert.True(b.InCell));
    }

    [Fact]
    public void A_tablix_gives_the_groups_of_its_rows_and_columns()
    {
        TablixLayout tablix = Assert.Single(Lay(TestRdl.DataSet("Lines", "Id"), TestRdl.Tablix("Grid", "Lines", "a", "b")).Tablixes);

        Assert.Equal(new[] { "(static)", "Lines" }, tablix.Rows.Select(r => r.Groups));
        Assert.Equal(new[] { 0.7, 0.95 }, tablix.Rows.Select(r => Math.Round(r.Start, 6)));
        Assert.Equal(2, tablix.Columns.Count);
        Assert.Equal(7, tablix.Cells.Count);                                  // corner, column header, 2 row headers, 3 body cells
    }

    [Fact]
    public void The_topmost_item_is_hit_and_a_line_is_hit_near_its_stroke()
    {
        DesignLayout layout = Lay(TestRdl.DataSet("Lines", "Id"),
            TestRdl.Tablix("Grid", "Lines", "a", "b") +
            "<Line Name=\"Rule\">" + TestRdl.Position("2in", "0in", "4in", "0in") + "</Line>");

        Assert.Equal("B", layout.HitTest(3, 1, 0.01)?.Item.Name);
        Assert.Equal("GroupHead", layout.HitTest(0.3, 1.1, 0.01)?.Item.Name);
        Assert.Equal("Rule", layout.HitTest(2, 2.005, 0.01)?.Item.Name);
        Assert.Null(layout.HitTest(2, 2.1, 0.01));
    }

    [Fact]
    public void The_tablix_around_an_item_in_a_cell_is_found()
    {
        DesignLayout layout = Lay(TestRdl.DataSet("Lines", "Id"), TestRdl.Tablix("Grid", "Lines", "a", "b"));
        RdlReportItem b = layout.Boxes.Single(x => x.Item.Name == "B").Item;

        Assert.Equal("Grid", layout.TablixAround(b)?.Tablix.Name);
    }
}
