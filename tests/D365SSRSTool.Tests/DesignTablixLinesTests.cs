using D365KnowledgeBase.Reports;
using D365SSRSTool.Contracts;
using D365SSRSTool.Core.Catalog;
using D365SSRSTool.Core.Design;
using D365SSRSTool.Core.ViewModels;

namespace D365SSRSTool.Tests;

/// <summary>Tablix rows and columns selected as themselves (their bar clicked), not the items of their cells: their size, visibility and commands.</summary>
public sealed class DesignTablixLinesTests : IDisposable
{
    private readonly FakePackagesFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    // Lines: columns 1in, 1.5in, 2in; header row H1..H3, details rows D1..D3 and N1 (2 columns), N3; column 2 hidden by Name.
    private static readonly string Rdl = TestRdl.Report2016(TestRdl.DataSet("Lines", "Id", "Name", "Amount", "Notes"),
        TestRdl.LinesTable().Replace("<TablixColumnHierarchy><TablixMembers><TablixMember /><TablixMember />",
            "<TablixColumnHierarchy><TablixMembers><TablixMember /><TablixMember><Visibility><Hidden>=Fields!Name.Value = \"\"</Hidden></Visibility></TablixMember>"),
        TestRdl.Textbox("Title", "Invoice", "0in", "0in", "2in", "0.3in"));

    private async Task<DesignViewModel> OpenAsync(string? rdl = null)
    {
        _folder.AddModel("Pkg", "Model", customizable: true);
        string path = _folder.WriteReport("Pkg", "Model", "Invoice", TestRdl.AxReport("Invoice", ("Report", rdl ?? Rdl)));
        var design = new DesignViewModel(new LabelTextService((_, _) => _ => null))
        {
            PackagesFolder = _folder.Root,
            ValidateRdl = (_, _) => Task.FromResult(new ValidateResponse { Schema = RdlNamespaces.Rdl2016 }),
        };
        await design.OpenAsync(new ReportEntry("Invoice", "Model", "Pkg", path));
        return design;
    }

    private static RdlReportItem Lines(DesignViewModel design) => design.Document!.FindItem("Lines")!;

    private static string Property(DesignViewModel design, string name) => design.Properties.Single(p => p.Name == name).Value;

    private static string? Edit(DesignViewModel design, string name, string text) => design.EditProperty(design.Properties.Single(p => p.Name == name), text);

    [Fact]
    public async Task A_row_selected_is_not_the_items_of_its_cells()
    {
        DesignViewModel design = await OpenAsync();
        design.SelectedItem = design.Document!.FindItem("D1");

        Assert.True(design.SelectLines(Lines(design), TablixAxis.Row, 1, 1));
        Assert.Empty(design.SelectedItems);
        Assert.Null(design.SelectedItem);
        Assert.Equal([1], design.SelectedLines!.Indexes);
        Assert.Equal("Lines", design.ActiveTablix?.Tablix.Name);
        Assert.Equal(("Row 2 of Lines", "Details"), (Property(design, "Kind"), Property(design, "Group")));
        Assert.Equal("Row 2 of Lines selected; double-click its bar to select the cells.", design.Status);

        design.SelectCellsOfLines();
        Assert.Null(design.SelectedLines);
        Assert.Equal(["D1", "D2", "D3"], design.SelectedItems.Select(i => i.Name));
        design.SelectLines(Lines(design), TablixAxis.Column, 0, 0);
        design.SelectedPart = DesignPart.Body;                                  // one kind at a time
        Assert.Null(design.SelectedLines);
        design.SelectLines(Lines(design), TablixAxis.Column, 0, 0);
        Assert.Null(design.SelectedPart);
        Assert.True(design.ClearSelection());
        Assert.Null(design.SelectedLines);
        Assert.False(design.SelectLines(Lines(design), TablixAxis.Row, 3, 3));
    }

    [Fact]
    public async Task Rows_join_and_leave_the_selection_one_direction_at_a_time()
    {
        DesignViewModel design = await OpenAsync();
        design.SelectLines(Lines(design), TablixAxis.Row, 2, 1);
        Assert.Equal([1, 2], design.SelectedLines!.Indexes);
        design.SelectLines(Lines(design), TablixAxis.Row, 0, 0, toggle: true);
        design.SelectLines(Lines(design), TablixAxis.Row, 1, 1, toggle: true);
        Assert.Equal([0, 2], design.SelectedLines!.Indexes);
        design.SelectLines(Lines(design), TablixAxis.Column, 1, 1, toggle: true);
        Assert.Equal((TablixAxis.Column, 1), (design.SelectedLines!.Axis, design.SelectedLines.Indexes.Single()));
        design.SelectLines(Lines(design), TablixAxis.Column, 1, 1, toggle: true);
        Assert.Null(design.SelectedLines);
    }

    [Fact]
    public async Task The_hidden_expression_of_a_column_is_on_the_column_not_on_its_tablix()
    {
        DesignViewModel design = await OpenAsync();
        design.SelectedItem = Lines(design);
        Assert.DoesNotContain(design.ExpressionSlots, s => s.Name.Contains("column", StringComparison.Ordinal));
        Assert.Equal("(static), hidden: =Fields!Name.Value = \"\"", Property(design, "Column 2"));

        design.SelectLines(Lines(design), TablixAxis.Column, 1, 1);
        Assert.Equal(["Visibility/Hidden"], design.ExpressionSlots.Select(s => s.Key));
        Assert.Equal("=Fields!Name.Value = \"\"", design.ExpressionDraft);
        Assert.Equal("=Fields!Name.Value = \"\"", Property(design, "Hidden"));
        design.ExpressionDraft = "=Fields!Name.Value = \"-\"";
        Assert.Null(design.ApplyExpressionDraft());
        Assert.Equal("Hidden of column 2 of Lines", design.History.UndoTitle);
        Assert.Equal([1], design.SelectedLines!.Indexes);                       // still selected, the edit shown
        Assert.Equal("=Fields!Name.Value = \"-\"", Property(design, "Hidden"));

        // Emptied, the Visibility goes with it.
        Assert.Null(Edit(design, "Hidden", ""));
        Assert.DoesNotContain("<Visibility", Lines(design).Element.OuterXml);
    }

    [Fact]
    public async Task Several_rows_are_hidden_sized_and_toggled_together()
    {
        DesignViewModel design = await OpenAsync();
        design.SelectLines(Lines(design), TablixAxis.Row, 0, 1);
        Assert.Equal("Rows 1, 2 of Lines", Property(design, "Kind"));
        Assert.Equal(DesignViewModel.Mixed, Property(design, "Height"));

        Assert.Null(Edit(design, "Hidden", "true"));
        Assert.Equal(2, Lines(design).Element.SelectNodes(".//*[local-name()='Hidden'][.='true']")!.Count);
        Assert.Null(Edit(design, "Height", "0.5in"));
        Assert.Equal(["0.5in", "0.5in", "0.2in"], Lines(design).AsTablix()!.RowHeights);
        Assert.Equal("1.2in", Lines(design).Height);
        Assert.Equal("Height of rows 1, 2 of Lines", design.History.UndoTitle);
        Assert.Equal("Height: \"high\" is not a size (1.5in, 2cm, 10mm, 12pt).", Edit(design, "Height", "high"));

        Assert.StartsWith("Nobody is no textbox of this report", Edit(design, "ToggleItem", "Nobody"), StringComparison.Ordinal);
        Assert.Null(Edit(design, "ToggleItem", "Title"));
        Assert.Null(Edit(design, "Hidden", ""));                                // the toggle stays
        Assert.Equal(("", "Title"), (Property(design, "Hidden"), Property(design, "ToggleItem")));
    }

    [Fact]
    public async Task Commands_act_on_the_rows_selected_and_select_the_new_one()
    {
        DesignViewModel design = await OpenAsync();
        design.SelectLines(Lines(design), TablixAxis.Column, 0, 1);
        Assert.Null(design.SelectedCellGroup(TablixAxis.Row));
        Assert.Null(design.InsertTablixColumn(right: false));                   // left of the first one selected
        Assert.Equal([0], design.SelectedLines!.Indexes);
        Assert.Equal(4, Lines(design).AsTablix()!.ColumnWidths.Count);
        design.SelectLines(Lines(design), TablixAxis.Column, 0, 1);
        Assert.Null(design.InsertTablixColumn(right: true));                    // right of the last one
        Assert.Equal([2], design.SelectedLines!.Indexes);

        // Undone: the column selected is gone, nothing is.
        design.Undo();
        Assert.Null(design.SelectedLines);
        Assert.False(design.CanRemoveSelection);
    }

    [Fact]
    public async Task Rows_selected_are_deleted_together_or_not_at_all()
    {
        DesignViewModel design = await OpenAsync(Rdl.Replace("=Fields!Notes.Value", "=ReportItems!H2.Value"));
        string before = design.CurrentDesignText()!;

        // The rows of the group go one by one; the last one would take the group with it: nothing is deleted.
        design.SelectLines(Lines(design), TablixAxis.Row, 1, 2);
        Assert.True(design.CanRemoveSelection);
        Assert.StartsWith("Row 2 is the only row of the group Details", design.RemoveSelected(), StringComparison.Ordinal);
        Assert.Equal(before, design.CurrentDesignText());
        Assert.Equal([1, 2], design.SelectedLines!.Indexes);

        // The header row and a details row together: what one reads of the other goes with it.
        design.SelectLines(Lines(design), TablixAxis.Row, 0, 0);
        Assert.StartsWith("H2 is read by", design.RemoveSelected(), StringComparison.Ordinal);
        design.SelectLines(Lines(design), TablixAxis.Row, 2, 2, toggle: true);
        Assert.Null(design.RemoveSelected());
        Assert.Equal("Rows 1, 3 of Lines deleted", design.History.UndoTitle);
        Assert.Equal(["0.2in"], Lines(design).AsTablix()!.RowHeights);
        Assert.Equal("Lines", design.SelectedItem?.Name);
        design.Undo();
        Assert.Equal(before, design.CurrentDesignText());
    }
}
