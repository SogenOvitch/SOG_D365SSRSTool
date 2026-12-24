using D365KnowledgeBase.Reports;
using D365SSRSTool.Core.Catalog;
using D365SSRSTool.Core.ViewModels;

namespace D365SSRSTool.Tests;

/// <summary>Tablix cells merged and split, from the selection.</summary>
public sealed class DesignMergeCellsTests : IDisposable
{
    private readonly FakePackagesFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    private async Task<DesignViewModel> OpenAsync(string items)
    {
        string rdl = TestRdl.Report2016(TestRdl.DataSet("Lines", "Id", "Name", "Amount", "Notes", "Item", "Month", "Qty"), items);
        string path = _folder.WriteReport("Pkg", "Model", "Invoice", TestRdl.AxReport("Invoice", ("Report", rdl)));
        var design = new DesignViewModel { PackagesFolder = _folder.Root };
        await design.OpenAsync(new ReportEntry("Invoice", "Model", "Pkg", path));
        return design;
    }

    private static RdlReportItem Item(DesignViewModel design, string name) => design.Document!.FindItem(name)!;

    private static void Range(DesignViewModel design, string from, string to)
    {
        design.SelectedItem = Item(design, from);
        Assert.True(design.SelectCellRange(Item(design, from), Item(design, to)));
    }

    // The items and spans of a row: "H1:2 - H3".
    private static string RowOf(DesignViewModel design, string tablix, int row, bool corner = false)
    {
        RdlTablix t = Item(design, tablix).AsTablix()!;
        return string.Join(" ", (corner ? t.CornerRows : t.Rows)[row].Select(c => c.Content is { } i
            ? i.Name + (c.ColSpan > 1 ? $":{c.ColSpan}" : "") + (c.RowSpan > 1 ? $"/{c.RowSpan}" : "") : "-"));
    }

    [Fact]
    public async Task Cells_of_a_row_are_merged_into_the_first_and_split_again()
    {
        DesignViewModel design = await OpenAsync(TestRdl.LinesTable());
        string read = design.Document!.ToText();
        Range(design, "H3", "H1");
        Assert.True(design.CanMergeCells);
        Assert.False(design.CanSplitCells);

        Assert.Null(design.MergeCells());

        Assert.Equal("H1:3 - -", RowOf(design, "Lines", 0));
        Assert.Equal("H1", design.SelectedItem!.Name);
        Assert.Contains("gone with the others: H2, H3", design.Status);
        Assert.Contains("<ColSpan>3</ColSpan>", design.SelectedItem.Element.ParentNode!.InnerXml.Replace($" xmlns=\"{RdlNamespaces.Rdl2016}\"", ""));
        Assert.True(design.CanSplitCells);

        Assert.Null(design.SplitCells());

        Assert.Equal("H1 Textbox1 Textbox2", RowOf(design, "Lines", 0));
        Assert.Equal("Bold", Item(design, "Textbox1").TextRuns[0].Style.FontWeight);                 // styled as the cell split
        Assert.Equal(["Textbox1", "Textbox2", "H1"], design.SelectedItems.Select(i => i.Name));

        design.Undo();
        Assert.Equal("H1:3 - -", RowOf(design, "Lines", 0));
        design.Undo();
        Assert.Equal(read, design.Document.ToText());
    }

    [Fact]
    public async Task A_merged_cell_takes_its_neighbour_too()
    {
        DesignViewModel design = await OpenAsync(TestRdl.LinesTable());
        Range(design, "N1", "N3");
        Assert.Null(design.MergeCells());
        Assert.Equal("N1:3 - -", RowOf(design, "Lines", 2));
    }

    [Fact]
    public async Task What_SSRS_cannot_merge_is_refused()
    {
        DesignViewModel design = await OpenAsync(TestRdl.LinesTable() + TestRdl.Textbox("Reader", "=ReportItems!D2.Value", "3in", "0in", "1in", "0.2in"));
        string read = design.Document!.ToText();
        Range(design, "H1", "D2");
        Assert.Contains("one row only", design.MergeCells());

        Range(design, "D1", "D2");
        Assert.Contains("D2 is read by Textbox Reader", design.MergeCells());

        design.SelectedItem = Item(design, "H1");
        Assert.False(design.CanMergeCells);
        Assert.Contains("Shift+click", design.MergeCells());
        Assert.Contains("merged cell first", design.SplitCells());
        Assert.Equal(read, design.Document.ToText());
    }

    [Fact]
    public async Task Columns_of_two_groups_are_not_merged()
    {
        DesignViewModel design = await OpenAsync(TestRdl.Matrix());
        design.SelectedItem = Item(design, "Amount");
        Assert.Null(design.InsertTablixColumn(right: true, outsideGroup: true));
        string added = design.SelectedItem!.Name;

        Range(design, "Amount", added);
        Assert.Contains("not in the same column group (ByMonth, none)", design.MergeCells());
        Range(design, "Qty", "Amount");
        Assert.Null(design.MergeCells());
    }

    [Fact]
    public async Task Corner_cells_are_merged_down_a_column()
    {
        DesignViewModel design = await OpenAsync(TestRdl.Matrix());
        Range(design, "Corner1", "Corner2");

        Assert.Null(design.MergeCells());
        Assert.Equal(("Corner1/2", "-"), (RowOf(design, "M", 0, corner: true), RowOf(design, "M", 1, corner: true)));

        Assert.Null(design.SplitCells());
        Assert.Equal(("Corner1", "Textbox1"), (RowOf(design, "M", 0, corner: true), RowOf(design, "M", 1, corner: true)));

        design.SelectedItem = Item(design, "Month");
        Assert.Contains("a header cell spans what its group holds", design.SplitCells());
    }
}
