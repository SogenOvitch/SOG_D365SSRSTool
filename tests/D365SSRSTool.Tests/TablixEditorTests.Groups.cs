using System.Xml.Linq;
using D365KnowledgeBase.Reports;
using D365SSRSTool.Core.Design;
using static D365SSRSTool.Tests.TestRdl;

namespace D365SSRSTool.Tests;

/// <summary>
/// Groups added (around a group, beside it) and deleted (alone, with their rows), as D365's designs hold them: no
/// header cell, header and footer rows kept with the group. The RDL stays indented as Visual Studio writes it, members
/// moved into a group included, and undo gives back the very text read.
/// </summary>
public sealed partial class TablixEditorTests
{
    // Indented as XDocument writes it (two spaces a level), as the fixtures are: what an indented edit must keep.
    private static void AssertIndented(string text) => Assert.Equal(XDocument.Parse(text).ToString(), text);

    private static RdlTablix Lines(RdlDocument document) => document.FindItem("Lines").AsTablix()!;

    [Fact]
    public void A_parent_group_wraps_the_details_with_a_header_and_a_footer_row_kept_with_it()
    {
        (RdlDocument document, TablixEditor editor, _) = Edit(LinesTable());
        string read = document.ToText();
        Assert.Equal("Lines_Group1", editor.SuggestGroupName());

        IReadOnlyList<RdlChange> changes = editor.AddGroup(
            new TablixGroupSpec(TablixAxis.Row, GroupPlacement.Parent, "Lines_Group1", "=Fields!Id.Value", Header: true, Footer: true), 2, out int first);

        RdlTablix tablix = Lines(document);
        Assert.Equal(1, first);                                                  // the header row
        Assert.Equal(["static[After]", "Lines_Group1"], tablix.RowMembers.Select(Member));
        Assert.Equal(["static[After]", "Details", "static[Before]"], tablix.RowMembers[1].Children.Select(Member));
        Assert.Equal(["=Fields!Id.Value"], tablix.RowMembers[1].GroupExpressions);
        Assert.Equal(["0.25in", "0.2in", "0.2in", "0.2in", "0.2in"], tablix.RowHeights);
        Assert.Equal("=Fields!Id.Value", tablix.Rows[1][0].Content!.TextRuns[0].Value);    // the header shows the group's value
        Assert.Equal(["D1", "D2", "D3"], RowCells(tablix, 2));
        Assert.Equal("1.05in", document.FindItem("Lines").Height);

        string text = document.ToText();
        AssertIndented(text);                                                    // the moved details member too
        UndoAll(changes);
        Assert.Equal(read, document.ToText());
        foreach (RdlChange change in changes) change.Redo();
        Assert.Equal(text, document.ToText());
    }

    [Fact]
    public void An_adjacent_group_is_a_grouped_member_with_one_new_row_beside_the_group()
    {
        (RdlDocument document, TablixEditor editor, _) = Edit(LinesTable());

        editor.AddGroup(new TablixGroupSpec(TablixAxis.Row, GroupPlacement.After, "Totals", "=Fields!Name.Value"), 1, out int at);

        RdlTablix tablix = Lines(document);
        Assert.Equal(3, at);
        Assert.Equal(["static[After]", "Details", "Totals"], tablix.RowMembers.Select(Member));
        Assert.True(tablix.RowMembers[2].IsLeaf);
        Assert.Equal(4, tablix.RowHeights.Count);
        Assert.Equal("0.85in", document.FindItem("Lines").Height);
        AssertIndented(document.ToText());

        // Beside a static row with no group: before the header row itself.
        editor.AddGroup(new TablixGroupSpec(TablixAxis.Row, GroupPlacement.Before, "Top", "=1"), 0, out int top);
        Assert.Equal(0, top);
        Assert.Equal(["Top", "static[After]", "Details", "Totals"], Lines(document).RowMembers.Select(Member));
    }

    [Fact]
    public void A_column_group_with_header_and_footer_columns_widens_a_span_it_falls_into()
    {
        (RdlDocument document, TablixEditor editor, _) = Edit(LinesTable());

        editor.AddGroup(new TablixGroupSpec(TablixAxis.Column, GroupPlacement.Parent, "ByName", "=Fields!Name.Value", Header: true, Footer: true), 1, out _);

        RdlTablix tablix = Lines(document);
        Assert.Equal(["1in", "1.5in", "1.5in", "1.5in", "2in"], tablix.ColumnWidths);
        Assert.Equal(["static", "ByName", "static"], tablix.ColumnMembers.Select(Member));
        Assert.Equal(["static", "static", "static"], tablix.ColumnMembers[1].Children.Select(Member));    // no KeepWithGroup on columns
        Assert.Equal(["N1", "(covered)", "(covered)", "Textbox5", "N3"], RowCells(tablix, 2));         // N1 spans the new header column
        Assert.Equal("3", tablix.Rows[2][0].Content!.Element.ParentNode!["ColSpan", tablix.Item.Element.NamespaceURI]!.InnerText);
        Assert.Equal("7.5in", document.FindItem("Lines").Width);
        AssertIndented(document.ToText());
    }

    [Fact]
    public void A_group_deleted_alone_leaves_its_members_in_its_place()
    {
        (RdlDocument document, TablixEditor editor, _) = Edit(LinesTable());
        string read = document.ToText();

        IReadOnlyList<RdlChange> changes = editor.DeleteGroup(TablixAxis.Row, 2, withRows: false);

        RdlTablix tablix = Lines(document);
        Assert.Equal(["static[After]", "static", "static"], tablix.RowMembers.Select(Member));
        Assert.Equal(3, tablix.RowHeights.Count);
        AssertIndented(document.ToText());
        UndoAll(changes);
        Assert.Equal(read, document.ToText());

        // A grouped leaf (details of one row) becomes a static one.
        (RdlDocument single, TablixEditor singleEditor, _) = Edit(LinesTable("<TablixMember><Group Name=\"Details\" /></TablixMember>", secondDetailRow: false));
        singleEditor.DeleteGroup(TablixAxis.Row, 1, withRows: false);
        Assert.Equal(["static[After]", "static"], Lines(single).RowMembers.Select(Member));
        AssertIndented(single.ToText());
    }

    [Fact]
    public void A_group_deleted_with_its_rows_takes_them_and_the_items_in_them()
    {
        (RdlDocument document, TablixEditor editor, _) = Edit(LinesTable());
        IReadOnlyList<string>? asked = null;

        editor.DeleteGroup(TablixAxis.Row, 1, withRows: true, (group, items) =>
        {
            asked = [group, .. items.Select(i => i.GetAttribute("Name"))];
            return null;
        });

        RdlTablix tablix = Lines(document);
        Assert.Equal(["Details", "D1", "D2", "D3", "N1", "N3"], asked);
        Assert.Equal(["static[After]"], tablix.RowMembers.Select(Member));
        Assert.Equal(["0.25in"], tablix.RowHeights);
        Assert.Equal("0.25in", document.FindItem("Lines").Height);
        AssertIndented(document.ToText());
    }

    [Fact]
    public void Group_edits_that_would_break_the_tablix_are_refused_and_change_nothing()
    {
        (RdlDocument document, TablixEditor editor, _) = Edit(LinesTable());
        string read = document.ToText();
        TablixGroupSpec Spec(string name, string expression = "=1") => new(TablixAxis.Row, GroupPlacement.Parent, name, expression);

        Assert.Equal("The name Details is already used in this report.", Assert.Throws<TablixEditException>(() => editor.AddGroup(Spec("Details"), 1, out _)).Message);
        Assert.Equal("The name D1 is already used in this report.", Assert.Throws<TablixEditException>(() => editor.AddGroup(Spec("D1"), 1, out _)).Message);
        Assert.Equal("\"1st\" is not a group name: a letter first, then letters, digits or _.", Assert.Throws<TablixEditException>(() => editor.AddGroup(Spec("1st"), 1, out _)).Message);
        Assert.Equal("Give the expression the group groups by.", Assert.Throws<TablixEditException>(() => editor.AddGroup(Spec("G", " "), 1, out _)).Message);
        Assert.Equal("Row 1 of Lines is in no group.", Assert.Throws<TablixEditException>(() => editor.DeleteGroup(TablixAxis.Row, 0, withRows: false)).Message);
        Assert.Equal("Sum uses it", Assert.Throws<TablixEditException>(() => editor.DeleteGroup(TablixAxis.Row, 1, withRows: false, (_, _) => "Sum uses it")).Message);
        Assert.Equal(read, document.ToText());

        // A group holding every row; a group with a header cell (the fixture tablix Grid: row header column).
        (RdlDocument all, TablixEditor allEditor, _) = Edit(LinesTable().Replace(
            "<TablixMember><KeepWithGroup>After</KeepWithGroup><RepeatOnNewPage>true</RepeatOnNewPage></TablixMember><TablixMember><Group Name=\"Details\" /><TablixMembers><TablixMember /><TablixMember /></TablixMembers></TablixMember>",
            "<TablixMember><Group Name=\"Details\" /><TablixMembers><TablixMember /><TablixMember /><TablixMember /></TablixMembers></TablixMember>"));
        Assert.Equal("The group Details holds every row of Lines: a tablix keeps at least one.", Assert.Throws<TablixEditException>(() => allEditor.DeleteGroup(TablixAxis.Row, 1, withRows: true)).Message);
        (RdlDocument grid, TablixEditor gridEditor, _) = Edit(TestRdl.Tablix("Grid", "Lines", "=Fields!Id.Value", "x"));
        Assert.Equal("The group Lines has a header cell: alone, its rows would have one header fewer than the others. Delete it with its rows.",
                     Assert.Throws<TablixEditException>(() => gridEditor.DeleteGroup(TablixAxis.Row, 1, withRows: false)).Message);
        Assert.Equal(read, document.ToText());
    }
}
