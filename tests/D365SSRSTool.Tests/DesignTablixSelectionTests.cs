using D365KnowledgeBase.Reports;
using D365SSRSTool.Contracts;
using D365SSRSTool.Core.Catalog;
using D365SSRSTool.Core.Design;
using D365SSRSTool.Core.ViewModels;

namespace D365SSRSTool.Tests;

/// <summary>
/// Step B: a tablix selected as Visual Studio's designer does it: its bars (groups, details rows), rows, columns and
/// cell ranges selected, a row or column sized, the tablix sized from its handles.
/// </summary>
public sealed class DesignTablixSelectionTests : IDisposable
{
    private readonly FakePackagesFolder _folder = new();

    // Lines: columns 1in, 1.5in, 2in; header row H1..H3, details rows D1..D3 and N1 (2 columns), N3.
    private static readonly string Rdl = TestRdl.Report2016(TestRdl.DataSet("Lines", "Id", "Name", "Amount", "Notes"), TestRdl.LinesTable(),
                                                            TestRdl.Textbox("Title", "Invoice", "0in", "0in", "2in", "0.3in"));

    public void Dispose() => _folder.Dispose();

    private async Task<DesignViewModel> OpenAsync()
    {
        _folder.AddModel("Pkg", "Model", customizable: true);
        string path = _folder.WriteReport("Pkg", "Model", "Invoice", TestRdl.AxReport("Invoice", ("Report", Rdl)));
        var design = new DesignViewModel(new LabelTextService((_, _) => _ => null))
        {
            PackagesFolder = _folder.Root,
            ValidateRdl = (_, _) => Task.FromResult(new ValidateResponse { Schema = RdlNamespaces.Rdl2016 }),
        };
        await design.OpenAsync(new ReportEntry("Invoice", "Model", "Pkg", path));
        return design;
    }

    private static string[] Selected(DesignViewModel design) => [.. design.SelectedItems.Select(i => i.Name)];

    [Fact]
    public async Task The_bars_belong_to_the_tablix_around_the_selection_and_mark_its_groups()
    {
        DesignViewModel design = await OpenAsync();
        Assert.Null(design.ActiveTablix);
        design.SelectedItem = design.Document!.FindItem("D2");

        TablixLayout lines = design.ActiveTablix!;
        Assert.Equal("Lines", lines.Tablix.Name);
        Assert.Equal([false, true, true], lines.Rows.Select(r => r.Details));
        Assert.Equal(["Details"], lines.Rows[1].Path);
        Assert.Empty(lines.Rows[0].Path);
        design.SelectedItem = design.Document.FindItem("Lines");
        Assert.Equal("Lines", design.ActiveTablix?.Tablix.Name);
    }

    [Fact]
    public async Task Rows_columns_and_cell_ranges_are_selected()
    {
        DesignViewModel design = await OpenAsync();
        RdlReportItem lines = design.Document!.FindItem("Lines")!;

        Assert.Equal(5, design.SelectTablixBands(lines, TablixAxis.Row, 2, 1));
        Assert.Equal(["D1", "D2", "D3", "N1", "N3"], Selected(design));
        design.SelectTablixBands(lines, TablixAxis.Column, 0, 0);
        Assert.Equal(["H1", "D1", "N1"], Selected(design));
        design.SelectTablixBands(lines, TablixAxis.Column, 2, 2, add: true);
        Assert.Equal(["H1", "D1", "N1", "H3", "D3", "N3"], Selected(design));

        Assert.True(design.SelectCellRange(design.Document.FindItem("H1")!, design.Document.FindItem("D2")!));
        Assert.Equal(["H1", "H2", "D1", "D2"], Selected(design));
        Assert.Equal("4 cells of Lines selected.", design.Status);
        Assert.False(design.SelectCellRange(design.Document.FindItem("H1")!, design.Document.FindItem("Title")!));
    }

    [Fact]
    public async Task A_row_or_column_is_sized_with_the_tablix_and_the_handles_size_its_last_column()
    {
        DesignViewModel design = await OpenAsync();
        RdlReportItem Lines() => design.Document!.FindItem("Lines")!;

        Assert.Null(design.SizeTablixBand(Lines(), TablixAxis.Column, 1, 0.26));
        Assert.Equal(["1in", "1.75in", "2in"], Lines().AsTablix()!.ColumnWidths);
        Assert.Equal("4.75in", Lines().Width);
        Assert.Equal("Width of column 2 of Lines", design.History.UndoTitle);
        Assert.Equal("Column 2 of Lines is now 1.75in wide.", design.Status);

        Assert.Null(design.SizeTablixBand(Lines(), TablixAxis.Row, 1, -1));
        Assert.Equal(["0.25in", "0.0625in", "0.2in"], Lines().AsTablix()!.RowHeights);
        Assert.Equal("0.5125in", Lines().Height);

        Assert.Null(design.Place(Lines(), 0, 0, 0.5, 0));                        // the right handle: the last column
        Assert.Equal(["1in", "1.75in", "2.5in"], Lines().AsTablix()!.ColumnWidths);
        Assert.Equal("5.25in", Lines().Width);
        design.Undo();
        design.Undo();
        design.Undo();
        Assert.Equal(["1in", "1.5in", "2in"], Lines().AsTablix()!.ColumnWidths);
        Assert.Equal("Lines has no body row 4.", design.SizeTablixBand(Lines(), TablixAxis.Row, 3, 0.1));
    }
}
