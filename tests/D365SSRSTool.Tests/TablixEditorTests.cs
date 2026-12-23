using System.Xml;
using System.Xml.Linq;
using D365KnowledgeBase.Reports;
using D365SSRSTool.Core.Design;
using static D365SSRSTool.Tests.TestRdl;

namespace D365SSRSTool.Tests;

/// <summary>
/// Tablix rows and columns inserted and deleted: body, member hierarchy and size kept in step, the RDL indented as
/// Visual Studio writes it, and undo back to the very text read.
/// </summary>
public sealed partial class TablixEditorTests
{
    /// <summary>The report, indented as Visual Studio writes it.</summary>
    private static RdlDocument Open(string tablix, string otherItems = "") =>
        RdlDocument.Parse(XDocument.Parse(TestRdl.Report2016(TestRdl.DataSet("Lines", "Id", "Name", "Amount", "Notes"), tablix + otherItems)).ToString());

    private static (RdlDocument Document, TablixEditor Editor, RdlReportItem Tablix) Edit(string tablix, string otherItems = "")
    {
        RdlDocument document = Open(tablix, otherItems);
        RdlReportItem item = document.FindItem(tablix.StartsWith("<Tablix Name=\"Lines\"", StringComparison.Ordinal) ? "Lines" : "Grid");
        return (document, new TablixEditor(document, item), item);
    }

    private static string[] RowCells(RdlTablix tablix, int row) =>
        tablix.Rows[row].Select(c => c.Content?.Name ?? "(covered)").ToArray();

    private static string Member(RdlTablixMember member) =>
        member.IsStatic ? "static" + (member.KeepWithGroup is { } keep ? $"[{keep}]" : "") : member.GroupName!;

    private static void UndoAll(IReadOnlyList<RdlChange> changes)
    {
        for (int i = changes.Count - 1; i >= 0; i--) changes[i].Undo();
    }

    [Fact]
    public void A_row_below_the_header_is_a_header_row_too_and_undo_writes_the_text_read()
    {
        (RdlDocument document, TablixEditor editor, RdlReportItem item) = Edit(LinesTable());
        string read = document.ToText();

        IReadOnlyList<RdlChange> changes = editor.Insert(TablixAxis.Row, 0, after: true, outsideGroup: false, out int at);

        RdlTablix tablix = document.FindItem("Lines").AsTablix()!;
        Assert.Equal(1, at);
        Assert.Equal(["0.25in", "0.25in", "0.2in", "0.2in"], tablix.RowHeights);
        Assert.Equal(["Textbox1", "Textbox2", "Textbox3"], RowCells(tablix, 1));
        Assert.Equal(["static[After]", "static[After]", "Details"], tablix.RowMembers.Select(Member));
        XmlElement newMember = tablix.RowMembers[1].Element;
        Assert.Equal("true", newMember["RepeatOnNewPage", newMember.NamespaceURI]?.InnerText);    // repeated as its neighbour
        Assert.Equal("0.9in", document.FindItem("Lines").Height);
        Assert.Equal(["Textbox1", "Textbox2", "Textbox3"], editor.Created);

        // Indented as its neighbours: the new row and its cells on lines of their own, as Visual Studio writes them.
        string text = document.ToText();
        Assert.Contains("</TablixRow>\r\n                <TablixRow>\r\n                  <Height>0.25in</Height>\r\n                  <TablixCells>\r\n                    <TablixCell>\r\n                      <CellContents>\r\n                        <Textbox Name=\"Textbox1\">", text);

        UndoAll(changes);
        Assert.Equal(read, document.ToText());
        foreach (RdlChange change in changes) change.Redo();
        Assert.Equal(text, document.ToText());
    }

    [Fact]
    public void New_cells_take_the_constant_style_of_the_cells_they_are_inserted_beside()
    {
        (RdlDocument document, TablixEditor editor, _) = Edit(LinesTable());

        editor.Insert(TablixAxis.Row, 0, after: true, outsideGroup: false, out _);

        RdlReportItem first = document.FindItem("Textbox1"), third = document.FindItem("Textbox3");
        string style = first.Element["Style", first.Element.NamespaceURI]!.OuterXml;
        Assert.Contains("<BottomBorder><Style>Solid</Style></BottomBorder>", Squeeze(style));
        Assert.DoesNotContain("BackgroundColor", style);                                   // an expression: left out
        Assert.Equal("Bold", first.TextRuns[0].Style.FontWeight);
        Assert.Contains("<TextAlign>Right</TextAlign>", Squeeze(third.Element.OuterXml));
        Assert.Equal(string.Empty, first.TextRuns[0].Value);
    }

    private static string Squeeze(string xml) => string.Concat(xml.Split('\n').Select(l => l.Trim()));

    [Fact]
    public void A_row_inside_the_details_group_is_one_more_static_member_of_it()
    {
        (RdlDocument document, TablixEditor editor, _) = Edit(LinesTable());

        editor.Insert(TablixAxis.Row, 1, after: true, outsideGroup: false, out int at);

        RdlTablix tablix = document.FindItem("Lines").AsTablix()!;
        Assert.Equal(2, at);
        Assert.Equal(3, tablix.RowMembers[1].Children.Count);
        Assert.Equal(["static[After]", "static", "static", "static"], tablix.RowLeaves.Select(Member));
        Assert.Equal(["Details", "Details", "Details"], tablix.RowLeaves.Skip(1).Select(l => l.Parent!.GroupName));
    }

    [Fact]
    public void A_row_outside_the_group_goes_after_it_and_keeps_with_it()
    {
        (RdlDocument document, TablixEditor editor, _) = Edit(LinesTable());
        Assert.Equal("Details", editor.GroupOf(TablixAxis.Row, 1));
        Assert.Null(editor.GroupOf(TablixAxis.Row, 0));

        editor.Insert(TablixAxis.Row, 1, after: true, outsideGroup: true, out int at);

        RdlTablix tablix = document.FindItem("Lines").AsTablix()!;
        Assert.Equal(3, at);                                                           // after the group's last row
        Assert.Equal(["static[After]", "Details", "static[Before]"], tablix.RowMembers.Select(Member));
        Assert.Equal(["Textbox1", "Textbox2", "Textbox3"], RowCells(tablix, 3));
    }

    [Fact]
    public void The_one_row_of_a_details_group_gets_static_members_for_it_and_the_new_row()
    {
        (RdlDocument document, TablixEditor editor, _) =
            Edit(LinesTable("<TablixMember><Group Name=\"Details\" /><KeepTogether>true</KeepTogether></TablixMember>", secondDetailRow: false));

        editor.Insert(TablixAxis.Row, 1, after: false, outsideGroup: false, out int at);

        RdlTablix tablix = document.FindItem("Lines").AsTablix()!;
        Assert.Equal(1, at);
        RdlTablixMember details = tablix.RowMembers[1];
        Assert.Equal("Details", details.GroupName);
        Assert.Equal(["static", "static"], details.Children.Select(Member));
        Assert.Equal(["Group", "TablixMembers", "KeepTogether"], details.Element.ChildNodes.OfType<XmlElement>().Select(e => e.LocalName));
        Assert.Equal(["Textbox1", "Textbox2", "Textbox3"], RowCells(tablix, 1));
        Assert.Equal(["D1", "D2", "D3"], RowCells(tablix, 2));
    }

    [Fact]
    public void A_column_inside_a_merged_cell_widens_it_and_the_other_rows_get_cells()
    {
        (RdlDocument document, TablixEditor editor, _) = Edit(LinesTable());
        string read = document.ToText();

        IReadOnlyList<RdlChange> changes = editor.Insert(TablixAxis.Column, 0, after: true, outsideGroup: false, out int at);

        RdlTablix tablix = document.FindItem("Lines").AsTablix()!;
        Assert.Equal(1, at);
        Assert.Equal(["1in", "1in", "1.5in", "2in"], tablix.ColumnWidths);
        Assert.Equal(["H1", "Textbox1", "H2", "H3"], RowCells(tablix, 0));
        Assert.Equal(["D1", "Textbox2", "D2", "D3"], RowCells(tablix, 1));
        Assert.Equal(["N1", "(covered)", "(covered)", "N3"], RowCells(tablix, 2));
        Assert.Equal(3, tablix.Rows[2][0].ColSpan);
        Assert.Equal(4, tablix.ColumnLeaves.Count);
        Assert.Equal("5.5in", document.FindItem("Lines").Width);
        Assert.Equal(["Textbox1", "Textbox2"], editor.Created);

        UndoAll(changes);
        Assert.Equal(read, document.ToText());
    }

    [Fact]
    public void A_column_a_merged_cell_covers_is_deleted_and_the_span_narrows()
    {
        (RdlDocument document, TablixEditor editor, _) = Edit(LinesTable());
        string read = document.ToText();

        IReadOnlyList<RdlChange> changes = editor.Delete(TablixAxis.Column, 1);

        RdlTablix tablix = document.FindItem("Lines").AsTablix()!;
        Assert.Equal(["1in", "2in"], tablix.ColumnWidths);
        Assert.Equal(["H1", "H3"], RowCells(tablix, 0));
        Assert.Equal(["N1", "N3"], RowCells(tablix, 2));
        Assert.Equal(1, tablix.Rows[2][0].ColSpan);
        Assert.Null(tablix.Rows[2][0].CellContents["ColSpan", tablix.Rows[2][0].CellContents.NamespaceURI]);   // no ColSpan of 1
        Assert.Equal(2, tablix.ColumnLeaves.Count);
        Assert.Equal("3in", document.FindItem("Lines").Width);

        UndoAll(changes);
        Assert.Equal(read, document.ToText());
    }

    [Fact]
    public void The_first_column_of_a_merged_cell_deleted_keeps_its_content()
    {
        (RdlDocument document, TablixEditor editor, _) = Edit(LinesTable());

        editor.Delete(TablixAxis.Column, 0);

        RdlTablix tablix = document.FindItem("Lines").AsTablix()!;
        Assert.Equal(["H2", "H3"], RowCells(tablix, 0));
        Assert.Equal(["N1", "N3"], RowCells(tablix, 2));                               // the merged cell, one column narrower
        Assert.Null(document.FindItem("H1"));
    }

    [Fact]
    public void A_row_deleted_takes_its_member_and_height()
    {
        (RdlDocument document, TablixEditor editor, _) = Edit(LinesTable());
        string read = document.ToText();

        IReadOnlyList<RdlChange> changes = editor.Delete(TablixAxis.Row, 0);

        RdlTablix tablix = document.FindItem("Lines").AsTablix()!;
        Assert.Equal(["0.2in", "0.2in"], tablix.RowHeights);
        Assert.Equal(["Details"], tablix.RowMembers.Select(Member));
        Assert.Equal("0.4in", document.FindItem("Lines").Height);
        UndoAll(changes);
        Assert.Equal(read, document.ToText());
    }

    [Theory]
    [InlineData(false, "the only row of the group Details")]
    [InlineData(true, "is read by Textbox Total")]
    public void A_row_that_would_take_a_group_or_an_item_still_read_is_kept(bool twoDetailRows, string reason)
    {
        (RdlDocument document, TablixEditor editor, _) = twoDetailRows
            ? Edit(LinesTable(), TestRdl.Textbox("Total", "=ReportItems!D3.Value", "2in", "0in", "1in", "0.25in"))
            : Edit(LinesTable("<TablixMember><Group Name=\"Details\" /></TablixMember>", secondDetailRow: false));
        string read = document.ToText();

        var refused = Assert.Throws<TablixEditException>(() =>
            editor.Delete(TablixAxis.Row, 1, items => items.Any(i => i.GetAttribute("Name") == "D3") ? "D3 is read by Textbox Total (ReportItems!D3)" : null));

        Assert.Contains(reason, refused.Message);
        Assert.Equal(read, document.ToText());
    }

    [Fact]
    public void A_row_outside_a_group_with_a_header_column_gets_a_header_cell()
    {
        // TestRdl.Tablix: a header row and a "Lines" group, each with a row header; a column header level; a corner.
        (RdlDocument document, TablixEditor editor, _) = Edit(TestRdl.Tablix("Grid", "Lines", "=Fields!Id.Value", "=Fields!Amount.Value"));

        editor.Insert(TablixAxis.Row, 1, after: true, outsideGroup: true, out int at);

        RdlTablix tablix = document.FindItem("Grid").AsTablix()!;
        Assert.Equal(2, at);
        RdlTablixMember total = tablix.RowMembers[2];
        Assert.Equal(("0.75in", "Before"), (total.HeaderSize, total.KeepWithGroup));
        Assert.Equal(["Textbox1", "Textbox2", "Textbox3"], editor.Created);              // two body cells, then the header
        Assert.Equal("Textbox3", total.HeaderContent!.Name);
        Assert.Single(tablix.CornerRows);                                                // the corner is as it was
    }

    [Fact]
    public void A_tablix_whose_members_do_not_match_its_body_is_left_alone()
    {
        string broken = LinesTable().Replace("<TablixMember /><TablixMember /><TablixMember /></TablixMembers></TablixColumnHierarchy>",
                                             "<TablixMember /><TablixMember /></TablixMembers></TablixColumnHierarchy>");
        (_, TablixEditor editor, _) = Edit(broken);

        Assert.Contains("3 body columns for 2 leaf members", Assert.Throws<TablixEditException>(() =>
            editor.Insert(TablixAxis.Column, 0, after: true, outsideGroup: false, out _)).Message);
    }
}
