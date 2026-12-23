using System.Xml;
using D365SSRSTool.Core.Design;
using D365SSRSTool.Core.ViewModels;

namespace D365SSRSTool.Tests;

/// <summary>Step D: a group selected shows its properties as rows of the panel, each edit one undo step; a rename carries what names the group.</summary>
public sealed partial class DesignGroupTests
{
    // The report of these tests with an interactive sort on the Name header, within the details group.
    private static readonly string SortedRdl = Rdl.Replace("<Textbox Name=\"H2\">",
        "<Textbox Name=\"H2\"><UserSort><SortExpression>=Fields!Name.Value</SortExpression><SortExpressionScope>Details</SortExpressionScope></UserSort>",
        StringComparison.Ordinal);

    private static string Text(DesignViewModel design, string localName) =>
        design.Document!.Xml.SelectSingleNode($"//*[local-name()='{localName}']")!.InnerText;

    private static PropertyRow Row(DesignViewModel design, string name, int nth = 0) =>
        design.Properties.Where(r => r.Name.Trim() == name).ElementAt(nth);

    private static string? Edit(DesignViewModel design, string name, string text, int nth = 0) => design.EditProperty(Row(design, name, nth), text);

    private async Task<DesignViewModel> OpenGroupAsync(string? rdl = null, string group = "Details")
    {
        DesignViewModel design = await OpenAsync(rdl);
        Assert.True(design.SelectGroup(group));
        return design;
    }

    [Fact]
    public async Task A_group_selected_shows_its_properties_and_what_names_it()
    {
        DesignViewModel design = await OpenAsync();
        design.SelectedItem = design.Document!.FindItem("D2");
        Assert.Equal([new TablixGroupRef(TablixAxis.Row, "Details")], design.SelectedCellGroups());

        Assert.True(design.SelectGroup("Details"));
        Assert.Empty(design.SelectedItems);                                      // a group, or items: not both
        Assert.Equal(("Row group (details) of Lines", "Details", "2 to 3", "1 expression (follows a rename)"),
                     (Row(design, "Kind").Value, Row(design, "Name").Value, Row(design, "Rows").Value, Row(design, "Scope of").Value));
        Assert.Equal(["=Fields!Id.Value", "=Fields!Name.Value", "=Fields!Amount.Value", "=Fields!Notes.Value"], Row(design, "Add group on").Options);
        Assert.Equal(["D1", "D2", "D3", "H1", "H2", "H3", "N1", "N3", "Total"], Row(design, "ToggleItem").Options);
        Assert.Equal("None", Row(design, "PageBreak").Value);
        Assert.Equal("Lines", design.ActiveTablix?.Tablix.Name);
        Assert.Contains("Name=\"Details\"", design.SelectedXml, StringComparison.Ordinal);

        design.SelectedItem = design.Document.FindItem("H2");
        Assert.Null(design.SelectedGroup);
        Assert.Empty(design.SelectedCellGroups());                               // the header row is in no group
        Assert.False(design.SelectGroup("Lines"));
    }

    [Fact]
    public async Task A_rename_carries_the_scope_expressions_and_interactive_sorts_and_the_group_stays_selected()
    {
        DesignViewModel design = await OpenGroupAsync(SortedRdl);

        Assert.Null(Edit(design, "Name", "Line"));
        Assert.Equal("=Sum(Fields!Amount.Value, \"Line\")", design.Document!.FindItem("Total")!.TextRuns[0].Value);
        Assert.Equal("Line", Text(design, "SortExpressionScope"));
        Assert.Equal("Changed the group Details of Lines: renamed Line (2 references to it changed too).", design.Status);
        Assert.Equal("Line", design.SelectedGroup?.Name);
        OutlineNode node = design.Outline.SelectMany(b => b.Children).Single(n => n.Title == "Lines").Children.Single(n => n.Group is not null);
        Assert.Equal(("Line", true), (node.Title, node.IsSelected));

        design.Undo();
        Assert.Equal("=Sum(Fields!Amount.Value, \"Details\")", design.Document.FindItem("Total")!.TextRuns[0].Value);
        Assert.Equal("Details", Text(design, "SortExpressionScope"));
        Assert.Equal("Details", Row(design, "Name").Value);                      // still selected, under its first name

        Assert.Equal("The name Lines is already used in this report.", Edit(design, "Name", "Lines"));
        Assert.False(design.HasUnsavedChanges);
    }

    [Fact]
    public async Task Expressions_sorts_break_and_visibility_are_added_changed_and_emptied_one_undo_step_each()
    {
        DesignViewModel design = await OpenGroupAsync();
        Assert.Null(Edit(design, "Add group on", "=Fields!Id.Value"));
        Assert.Null(Edit(design, "Add group on", "=Fields!Name.Value"));
        Assert.Null(Edit(design, "Add sort", "=Fields!Name.Value"));
        Assert.Null(Edit(design, "Direction", "descending"));
        Assert.Null(Edit(design, "PageBreak", "between"));
        Assert.Null(Edit(design, "ToggleItem", "H1"));
        Assert.Equal(("Row group of Lines", "=Fields!Name.Value", "Descending", "Between", "H1"),
                     (Row(design, "Kind").Value, Row(design, "Group on 2").Value, Row(design, "Direction").Value, Row(design, "PageBreak").Value, Row(design, "ToggleItem").Value));

        Assert.Null(Edit(design, "Group on 1", string.Empty));                   // emptied: it goes, the next one moves up
        Assert.Equal("=Fields!Name.Value", Row(design, "Group on 1").Value);
        design.Undo();
        Assert.Equal("=Fields!Id.Value", Row(design, "Group on 1").Value);

        Assert.StartsWith("PageBreak: None or Start", Edit(design, "PageBreak", "Often"), StringComparison.Ordinal);
        Assert.Equal("Nobody is no textbox of this report: the toggle item is a textbox that shows or hides the group.", Edit(design, "ToggleItem", "Nobody"));
    }

    [Fact]
    public async Task A_filter_waits_for_its_value_and_a_variable_is_named_then_given_one()
    {
        DesignViewModel design = await OpenGroupAsync();
        Assert.Null(Edit(design, "Add filter", "=Fields!Amount.Value"));
        Assert.Equal("The filter on =Fields!Amount.Value (Equal) takes one value. Not applied until then.", design.Status);
        Assert.False(design.HasUnsavedChanges);
        Assert.Null(Edit(design, "Operator", "GreaterThan"));
        Assert.Null(Edit(design, "Value", "=0"));
        Assert.Equal("Changed the group Details of Lines: filtered on =Fields!Amount.Value GreaterThan =0.", design.Status);

        // A written filter whose operator takes another value: as it was in the design until the value is there.
        Assert.Null(Edit(design, "Operator", "Between"));
        Assert.Equal("GreaterThan", Text(design, "Operator"));
        Assert.Null(Edit(design, "Add variable", "Shown"));                      // another edit meanwhile
        Assert.Equal("Between", Row(design, "Operator").Value);
        Assert.Null(Edit(design, "Value 2", "=9"));
        Assert.Equal(["=Fields!Amount.Value", "Between", "=0", "=9"],
                     design.Document!.Xml.SelectSingleNode("//*[local-name()='Filters']")!.SelectNodes(".//text()")!.Cast<XmlNode>().Select(t => t.Value!.Trim()).Where(t => t.Length > 0));
        Assert.Null(Edit(design, "Value", "=Fields!Name.Value"));                // the variable's: the filter's are Value 1 and 2
        Assert.Equal(("Shown", "=Fields!Name.Value"), (Row(design, "Variable 1").Value, Row(design, "Value").Value));
        Assert.Equal("\"1st\" is not a variable name: a letter first, then letters, digits or _.", Edit(design, "Add variable", "1st"));

        Assert.Null(Edit(design, "Filter 1", string.Empty));
        Assert.Null(design.Document.Xml.SelectSingleNode("//*[local-name()='Filters']"));
    }

    [Fact]
    public async Task The_bottom_pane_writes_the_expressions_of_the_group()
    {
        DesignViewModel design = await OpenGroupAsync();
        string? Apply(string key, string text)
        {
            design.SelectedSlot = design.ExpressionSlots.Single(s => s.Key == key);
            design.ExpressionDraft = text;
            return design.ApplyExpressionDraft();
        }

        Assert.Null(Apply("Group on/Add group on", "=Fields!Name.Value"));
        Assert.Equal("Group on/Group on 1", design.SelectedSlot?.Key);           // the one just added
        Assert.Contains("Fields!Name.Value  (Lines)", design.SelectedReferences);
        Assert.Contains("Fields!Amount.Value", design.InsertableFields);
        Assert.Null(Apply("Sort/Add sort", "=Fields!Amount.Value"));
        Assert.Null(Apply("Visibility/Hidden", "=Fields!Amount.Value = 0"));
        Assert.Equal("=Fields!Amount.Value = 0", Row(design, "Hidden").Value);
        Assert.Null(Apply("Visibility/Hidden", string.Empty));
        Assert.Null(design.Document!.Xml.SelectSingleNode("//*[local-name()='Visibility']"));     // not left empty
        Assert.Null(Apply("Group/PageName", "=Fields!Name.Value"));
        Assert.Equal("PageName of the group Details", design.History.UndoTitle);
        Assert.DoesNotContain(design.ExpressionSlots, s => s.Name == "ResetPageNumber");          // no page break to act on
        Assert.Null(Edit(design, "PageBreak", "Start"));
        Assert.Contains(design.ExpressionSlots, s => s.Name == "ResetPageNumber");
    }

    [Fact]
    public async Task A_group_an_interactive_sort_names_is_not_deleted()
    {
        DesignViewModel design = await OpenAsync(SortedRdl.Replace(", &quot;Details&quot;)", ")", StringComparison.Ordinal));
        design.SelectedItem = design.Document!.FindItem("D1");

        Assert.Equal("H2 sorts interactively within the group Details (SortExpressionScope): change its interactive sort first.",
                     design.DeleteTablixGroup(TablixAxis.Row, withRows: false));
        Assert.False(design.HasUnsavedChanges);
        Assert.IsType<XmlElement>(design.Document.Xml.SelectSingleNode("//*[local-name()='Group'][@Name='Details']"));
    }
}
