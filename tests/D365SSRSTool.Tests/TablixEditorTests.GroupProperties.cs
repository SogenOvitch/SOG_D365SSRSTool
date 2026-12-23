using System.Xml;
using D365KnowledgeBase.Reports;
using D365SSRSTool.Core.Design;
using static D365SSRSTool.Tests.TestRdl;

namespace D365SSRSTool.Tests;

/// <summary>
/// A group's properties read and changed. Only the parts that change are written, in Visual Studio's order; what the
/// dialog does not show (filters, data element names) stays; undo gives back the very text read.
/// </summary>
public sealed partial class TablixEditorTests
{
    // A details group as D365 writes one, with a filter, a sort, a page break and a visibility, and its data element names.
    private const string SetDetails =
        "<TablixMember><Group Name=\"Details\"><GroupExpressions><GroupExpression>=Fields!Id.Value</GroupExpression></GroupExpressions>" +
        "<PageBreak><BreakLocation>Between</BreakLocation></PageBreak>" +
        "<Filters><Filter><FilterExpression>=Fields!Amount.Value</FilterExpression><Operator>GreaterThan</Operator><FilterValues><FilterValue>0</FilterValue></FilterValues></Filter></Filters>" +
        "<DataElementName>Detail</DataElementName></Group>" +
        "<SortExpressions><SortExpression><Value>=Fields!Name.Value</Value><Direction>Descending</Direction></SortExpression></SortExpressions>" +
        "<TablixMembers><TablixMember /><TablixMember /></TablixMembers>" +
        "<Visibility><Hidden>=Fields!Amount.Value = 0</Hidden></Visibility>" +
        "<DataElementName>Detail_Collection</DataElementName><KeepTogether>true</KeepTogether></TablixMember>";

    private static XmlElement DetailsMember(RdlDocument document) => (XmlElement)document.Xml.SelectSingleNode("//*[local-name()='Group'][@Name='Details' or @Name='Line']")!.ParentNode!;

    private static string[] ChildNames(XmlElement element) => element.ChildNodes.OfType<XmlElement>().Select(e => e.LocalName).ToArray();

    [Fact]
    public void A_group_s_properties_are_read_as_the_dialog_shows_them()
    {
        (_, TablixEditor editor, _) = Edit(LinesTable(SetDetails));

        TablixGroupProperties read = editor.GroupProperties("Details", out TablixAxis axis);

        Assert.Equal(TablixAxis.Row, axis);
        Assert.Equal(("Details", "Between", "=Fields!Amount.Value = 0", ""), (read.Name, read.PageBreak, read.Hidden, read.ToggleItem));
        Assert.Equal(["=Fields!Id.Value"], read.Expressions);
        Assert.Equal([new TablixGroupSort("=Fields!Name.Value", Descending: true)], read.Sorts);
        Assert.Equal([new TablixGroupRef(TablixAxis.Row, "Details")], editor.GroupsAround(TablixAxis.Row, 2));
        Assert.Empty(editor.GroupsAround(TablixAxis.Row, 0));
        Assert.Throws<TablixEditException>(() => editor.GroupProperties("Nope", out _));
    }

    [Fact]
    public void Every_property_changed_keeps_what_the_dialog_does_not_show_and_undo_writes_the_text_read()
    {
        (RdlDocument document, TablixEditor editor, _) = Edit(LinesTable(SetDetails));
        string read = document.ToText();

        IReadOnlyList<RdlChange> changes = editor.SetGroupProperties("Details", new TablixGroupProperties(
            "Line", ["=Fields!Id.Value", "=Fields!Name.Value"], [new TablixGroupSort("=Fields!Amount.Value")], "Start", "", "H1"));

        TablixGroupProperties now = editor.GroupProperties("Line", out _);
        Assert.Equal(("Line", "Start", "", "H1"), (now.Name, now.PageBreak, now.Hidden, now.ToggleItem));
        Assert.Equal(["=Fields!Id.Value", "=Fields!Name.Value"], now.Expressions);
        Assert.Equal([new TablixGroupSort("=Fields!Amount.Value")], now.Sorts);
        XmlElement member = DetailsMember(document);
        Assert.Equal(["Group", "SortExpressions", "TablixMembers", "Visibility", "DataElementName", "KeepTogether"], ChildNames(member));
        Assert.Equal(["GroupExpressions", "PageBreak", "Filters", "DataElementName"], ChildNames(member.ChildNodes.OfType<XmlElement>().First()));
        Assert.Equal("Line", Lines(document).RowMembers[1].GroupName);

        string text = document.ToText();
        AssertIndented(text);
        UndoAll(changes);
        Assert.Equal(read, document.ToText());
        foreach (RdlChange change in changes) change.Redo();
        Assert.Equal(text, document.ToText());
    }

    [Fact]
    public void Cleared_properties_take_their_elements_away_and_new_ones_go_in_visual_studio_s_order()
    {
        (RdlDocument document, TablixEditor editor, _) = Edit(LinesTable(SetDetails));

        editor.SetGroupProperties("Details", new TablixGroupProperties("Details", [], [], "None"));

        XmlElement member = DetailsMember(document);
        Assert.Equal(["Group", "TablixMembers", "DataElementName", "KeepTogether"], ChildNames(member));
        Assert.Equal(["Filters", "DataElementName"], ChildNames(member.ChildNodes.OfType<XmlElement>().First()));    // a details group again
        Assert.Empty(Lines(document).RowMembers[1].GroupExpressions);
        AssertIndented(document.ToText());

        // On the bare details member of the fixture: a sort after the group, a visibility after the members.
        (RdlDocument plain, TablixEditor plainEditor, _) = Edit(LinesTable());
        plainEditor.SetGroupProperties("Details", new TablixGroupProperties("Details", [], [new TablixGroupSort("=Fields!Id.Value", true)], "None", "true", "H2"));
        Assert.Equal(["Group", "SortExpressions", "TablixMembers", "Visibility"], ChildNames(DetailsMember(plain)));
        TablixGroupProperties set = plainEditor.GroupProperties("Details", out _);
        Assert.Equal(("None", "true", "H2"), (set.PageBreak, set.Hidden, set.ToggleItem));
        Assert.Equal([new TablixGroupSort("=Fields!Id.Value", Descending: true)], set.Sorts);
        AssertIndented(plain.ToText());
    }

    [Fact]
    public void Nothing_changed_is_no_change_and_wrong_values_are_refused()
    {
        (RdlDocument document, TablixEditor editor, _) = Edit(LinesTable(SetDetails));
        string read = document.ToText();
        TablixGroupProperties same = editor.GroupProperties("Details", out _);

        Assert.Empty(editor.SetGroupProperties("Details", same with { Expressions = [.. same.Expressions, " "] }));   // a blank line is no expression

        string Refusal(TablixGroupProperties wanted) => Assert.Throws<TablixEditException>(() => editor.SetGroupProperties("Details", wanted)).Message;
        Assert.Equal("\"2nd\" is not a group name: a letter first, then letters, digits or _.", Refusal(same with { Name = "2nd" }));
        Assert.Equal("The name H1 is already used in this report.", Refusal(same with { Name = "H1" }));
        Assert.Equal("\"Sometimes\" is no page break: None, Start, End, StartAndEnd, Between.", Refusal(same with { PageBreak = "Sometimes" }));
        Assert.Equal("Lines is no textbox of this report: the toggle item is a textbox that shows or hides the group.", Refusal(same with { ToggleItem = "Lines" }));
        Assert.Equal(read, document.ToText());
    }
}
