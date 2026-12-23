using D365SSRSTool.Core.Design;
using D365SSRSTool.Core.ViewModels;

namespace D365SSRSTool.Tests;

/// <summary>Step D: the groups of a tablix as nodes of the outline, and the menu's commands on the group selected there.</summary>
public sealed partial class DesignGroupTests
{
    // "Lines[H1 H2 Details[D1]]": a node and what is under it.
    private static string Shape(OutlineNode node) => node.Title + (node.Children.Count == 0 ? "" : $"[{string.Join(" ", node.Children.Select(Shape))}]");

    private static OutlineNode Table(DesignViewModel design, string name = "Lines") =>
        design.Outline.SelectMany(b => b.Children).Single(n => n.Title == name);

    // Lines with the details inside a group ByName, which has a header row of its own (rows: header, ByName's, two details).
    private async Task<DesignViewModel> OpenNestedAsync()
    {
        DesignViewModel design = await OpenAsync();
        design.SelectedItem = design.Document!.FindItem("D2");
        Assert.Null(design.AddTablixGroup(new TablixGroupSpec(TablixAxis.Row, GroupPlacement.Parent, "ByName", "=Fields!Name.Value", Header: true)));
        return design;
    }

    private static IEnumerable<string> Rows(DesignViewModel design) => design.Layout!.Tablixes.Single().Rows.Select(r => r.Groups);

    [Fact]
    public async Task Groups_are_nodes_with_their_subgroups_and_the_items_of_their_rows()
    {
        DesignViewModel design = await OpenAsync();
        Assert.Equal("Lines[H1 H2 H3 Details[D1 D2 D3 N1 N3]]", Shape(Table(design)));
        Assert.Equal("Row group (details)", Table(design).Children[3].Kind);

        design = await OpenNestedAsync();
        Assert.Equal("Lines[H1 H2 H3 ByName[Textbox1 Textbox2 Textbox3 Details[D1 D2 D3 N1 N3]]]", Shape(Table(design)));
        design.Undo();
        Assert.Equal("Lines[H1 H2 H3 Details[D1 D2 D3 N1 N3]]", Shape(Table(design)));

        // Row headers and a corner: a group's header is under it, the corner under the tablix.
        design = await OpenAsync(TestRdl.Report2016(TestRdl.DataSet("Lines", "Id"), TestRdl.Tablix("T", "Lines", "a", "b")));
        Assert.Equal("T[ColHead RowHead Head Lines[GroupHead A B] Corner]", Shape(Table(design, "T")));
    }

    [Fact]
    public async Task A_column_group_holds_the_cells_that_are_in_no_row_group()
    {
        DesignViewModel design = await OpenAsync();
        design.SelectedItem = design.Document!.FindItem("H3");
        Assert.Null(design.AddTablixGroup(new TablixGroupSpec(TablixAxis.Column, GroupPlacement.Parent, "ByAmount", "=Fields!Amount.Value")));
        Assert.Equal("Lines[H1 H2 Details[D1 D2 D3 N1 N3] ByAmount[H3]]", Shape(Table(design)));

        Assert.True(design.SelectGroup("ByAmount"));
        Assert.Equal(("Column group of Lines", "3"), (Row(design, "Kind").Value, Row(design, "Columns").Value));
        Assert.Equal(("ByAmount", null), (design.SelectedCellGroup(TablixAxis.Column), design.SelectedCellGroup(TablixAxis.Row)));
        Assert.Null(design.InsertTablixColumn(right: true));
        Assert.Equal(["(static)", "(static)", "ByAmount", "ByAmount"], design.Layout!.Tablixes.Single().Columns.Select(c => c.Groups));
    }

    [Fact]
    public async Task Selecting_a_group_marks_its_node_open_and_Escape_clears_it()
    {
        DesignViewModel design = await OpenNestedAsync();
        Assert.True(design.SelectGroup("Details"));
        OutlineNode byName = Table(design).Children[3];
        Assert.True(byName.IsExpanded && Table(design).IsExpanded && byName.Children[3].IsSelected);

        design.SelectedPart = DesignPart.Body;
        Assert.Null(design.SelectedGroup);
        Assert.True(design.SelectGroup("ByName"));
        Assert.Null(design.SelectedPart);
        Assert.True(byName.IsSelected);

        Assert.True(design.ClearSelection());
        Assert.False(byName.IsSelected);
        Assert.Empty(design.Properties);

        design.SelectGroup("ByName");
        design.Undo();                                                            // the group is no longer in the design
        Assert.Null(design.SelectedGroup);
        Assert.Empty(design.Properties);
    }

    [Fact]
    public async Task The_commands_act_on_the_group_selected_not_on_the_one_around_its_first_row()
    {
        DesignViewModel design = await OpenNestedAsync();
        design.SelectGroup("ByName");
        Assert.Null(design.InsertTablixRow(below: true));                         // last in ByName, not in Details
        Assert.Equal(["(static)", "ByName", "ByName / Details", "ByName / Details", "ByName"], Rows(design));
        design.SelectGroup("ByName");
        Assert.Null(design.InsertTablixRow(below: false));                        // first in it, beside its header row
        Assert.Equal(["(static)", "ByName", "ByName", "ByName / Details", "ByName / Details", "ByName"], Rows(design));
        design.SelectGroup("ByName");
        Assert.Null(design.InsertTablixRow(below: true, outsideGroup: true));
        Assert.Equal("(static)", Rows(design).Last());
        design.Undo();
        design.Undo();
        design.Undo();

        // ByName has no row of its own here: its first row is in Details.
        design.SelectedItem = design.Document!.FindItem("Textbox1");
        Assert.Null(design.DeleteTablixRow());
        Assert.Equal(["(static)", "ByName / Details", "ByName / Details"], Rows(design));
        design.SelectGroup("ByName");
        Assert.Equal("the group ByName", design.NewGroupDraft(TablixAxis.Row, GroupPlacement.Parent)?.Around);
        Assert.Null(design.AddTablixGroup(new TablixGroupSpec(TablixAxis.Row, GroupPlacement.Parent, "Outer", "=Fields!Id.Value")));
        Assert.Equal(["(static)", "Outer / ByName / Details", "Outer / ByName / Details"], Rows(design));
        design.SelectGroup("ByName");
        Assert.Null(design.DeleteTablixGroup(TablixAxis.Row, withRows: false));
        Assert.Equal("Deleted the group ByName of Lines; its rows are kept.", design.Status);
        Assert.Equal(["(static)", "Outer / Details", "Outer / Details"], Rows(design));
    }
}
