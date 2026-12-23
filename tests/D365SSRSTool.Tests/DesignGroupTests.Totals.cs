using System.Xml;
using D365KnowledgeBase.Reports;
using D365SSRSTool.Core.Design;
using D365SSRSTool.Core.ViewModels;

namespace D365SSRSTool.Tests;

/// <summary>Add total row or column, by the rules of Visual Studio's designer, and the entries of a group's lists taken away by their button.</summary>
public sealed partial class DesignGroupTests
{
    // Amount and Notes numbers, the other fields strings: Notes is shown on the second details row, over two columns.
    private static string Typed(string rdl, params string[] numbers) => numbers.Aggregate(rdl, (text, field) => text.Replace(
        $"<DataField>{field}</DataField><rd:TypeName>System.String<", $"<DataField>{field}</DataField><rd:TypeName>System.Double<", StringComparison.Ordinal));

    private static List<string?> Values(DesignViewModel design, int row) =>
        [.. design.Document!.FindItem("Lines")!.AsTablix()!.Rows[row].Select(c => c.Content is { } item ? item.TextRuns[0].Value ?? "" : null)];

    // "After, repeated": the KeepWithGroup and RepeatOnNewPage of the member of a body row.
    private static string Kept(DesignViewModel design, int row)
    {
        XmlElement member = design.Document!.FindItem("Lines")!.AsTablix()!.RowLeaves[row].Element;
        string? Property(string name) => member.ChildNodes.OfType<XmlElement>().FirstOrDefault(e => e.LocalName == name)?.InnerText;
        return Property("KeepWithGroup") + (Property("RepeatOnNewPage") == "true" ? ", repeated" : "");
    }

    // The value of the textbox selected (or another property of it), through the bottom pane.
    private static string? SetValue(DesignViewModel design, string value, string slot = "/Value")
    {
        design.SelectedSlot = design.ExpressionSlots.Single(s => s.Key.EndsWith(slot, StringComparison.Ordinal));
        design.ExpressionDraft = value;
        return design.ApplyExpressionDraft();
    }

    [Fact]
    public async Task A_total_after_the_group_sums_its_numeric_fields_and_is_kept_with_it()
    {
        DesignViewModel design = await OpenAsync(Typed(Rdl, "Amount").Replace("<Style></Style></TextRun></TextRuns><Style><TextAlign>Right</TextAlign>",
            "<Style><Format>N2</Format></Style></TextRun></TextRuns><Style><TextAlign>Right</TextAlign>", StringComparison.Ordinal));
        design.SelectedItem = design.Document!.FindItem("D2");

        Assert.Null(await design.AddTablixTotalAsync(TablixAxis.Row, before: false));
        Assert.Equal(["(static)", "Details", "Details", "(static)"], Rows(design));
        Assert.Equal(["", "", "=Sum(Fields!Amount.Value)"], Values(design, 3));   // Id and Name are text; the second row has no number
        Assert.Equal("Before", Kept(design, 3));
        Assert.Equal("Added a total after the group Details of Lines: =Sum(Fields!Amount.Value).", design.Status);
        Assert.Equal("=Sum(Fields!Amount.Value)", design.SelectedItem!.TextRuns[0].Value);
        Assert.Contains("<Format>N2</Format>", design.SelectedItem.Element.OuterXml, StringComparison.Ordinal);
        Assert.Equal("0.85in", design.Document.FindItem("Lines")!.Property("Height"));

        design.Undo();
        Assert.Equal(3, design.Document.FindItem("Lines")!.AsTablix()!.Rows.Count);
        Assert.False(design.HasUnsavedChanges);
    }

    [Fact]
    public async Task A_total_before_the_group_repeats_as_the_header_row_above_it_must()
    {
        DesignViewModel design = await OpenGroupAsync(Typed(Rdl, "Amount", "Notes"));
        Assert.Null(await design.AddTablixTotalAsync(TablixAxis.Row, before: true));

        // A row for each details row with something to total, in their order; Notes keeps its two columns.
        Assert.Equal(["(static)", "(static)", "(static)", "Details", "Details"], Rows(design));
        Assert.Equal(["", "", "=Sum(Fields!Amount.Value)"], Values(design, 1));
        Assert.Equal(["=Sum(Fields!Notes.Value)", null, ""], Values(design, 2));
        Assert.Equal(2, design.Document!.FindItem("Lines")!.AsTablix()!.Rows[2][0].ColSpan);
        // Static rows side by side must have the same RepeatOnNewPage to publish.
        Assert.Equal(["After, repeated", "After, repeated", "After, repeated"], Enumerable.Range(0, 3).Select(r => Kept(design, r)));

        design.Undo();
        design.SelectGroup("Details");
        Assert.Null(design.InsertTablixRow(below: false, outsideGroup: true));    // so does a row inserted there
        Assert.Equal("After, repeated", Kept(design, 1));
    }

    [Fact]
    public async Task The_total_of_an_outer_group_leaves_out_the_rows_kept_with_its_subgroup_and_copies_aggregates()
    {
        // ByName around the details, with a header row showing Sum(Amount); a total of ByName: the details' amounts only.
        DesignViewModel design = await OpenAsync(Typed(Rdl, "Amount"));
        design.SelectedItem = design.Document!.FindItem("D2");
        Assert.Null(design.AddTablixGroup(new TablixGroupSpec(TablixAxis.Row, GroupPlacement.Parent, "ByName", "=Fields!Name.Value", Header: true)));
        design.SelectedItem = design.Document.FindItem("Textbox3");
        Assert.Null(SetValue(design, "=Sum(Fields!Amount.Value) / 2"));
        design.SelectGroup("ByName");
        Assert.Null(await design.AddTablixTotalAsync(TablixAxis.Row, before: false));
        Assert.Equal(["(static)", "ByName", "ByName / Details", "ByName / Details", "(static)"], Rows(design));
        Assert.Equal(["", "", "=Sum(Fields!Amount.Value)"], Values(design, 4));
        design.Undo();

        // Of Details: beside it, within ByName. An aggregate in a details cell is copied, one over the group is not.
        design.SelectedItem = design.Document.FindItem("D1");
        Assert.Null(SetValue(design, "=Count(Fields!Id.Value)"));
        design.SelectedItem = design.Document.FindItem("D2");
        Assert.Null(SetValue(design, "=Max(Fields!Amount.Value, \"Details\")"));
        Assert.Null(await design.AddTablixTotalAsync(TablixAxis.Row, before: false));
        Assert.Equal(["(static)", "ByName", "ByName / Details", "ByName / Details", "ByName"], Rows(design));
        Assert.Equal(["=Count(Fields!Id.Value)", "", "=Sum(Fields!Amount.Value)"], Values(design, 4));
    }

    [Fact]
    public async Task A_total_takes_the_format_and_alignment_expressions_of_its_field_also_one_blank_when_zero()
    {
        const string Format = "=Microsoft.Dynamics.Framework.Reports.BuiltInMethods.GetExtendedDataTypeFormat(\"AmountMST\", Parameters!AX_RenderingCulture.Value)";

        DesignViewModel design = await OpenAsync(Typed(Rdl, "Amount").Replace(
            TestRdl.Box("D3", "=Fields!Amount.Value", paragraphStyle: "<TextAlign>Right</TextAlign>"),
            TestRdl.Box("D3", "=iif(Fields!Amount.Value =0,space(0), Fields!Amount.Value)",
                        runStyle: $"<Color>=IIf(Fields!Amount.Value &lt; 0, \"Red\", \"Black\")</Color><Format>{Format}</Format>",
                        paragraphStyle: "<TextAlign>=\"Right\"</TextAlign>"),
            StringComparison.Ordinal));
        design.SelectGroup("Details");

        Assert.Null(await design.AddTablixTotalAsync(TablixAxis.Row, before: false));
        XmlElement total = design.SelectedItem!.Element;
        string? Text(string name) => total.SelectSingleNode($".//*[local-name()='{name}']")?.InnerText;
        Assert.Equal(("=Sum(Fields!Amount.Value)", Format, "=\"Right\"", null), (Text("Value"), Text("Format"), Text("TextAlign"), Text("Color")));

    }

    [Theory]
    [InlineData("AmountMST", true, "=Microsoft.Dynamics.Framework.Reports.BuiltInMethods.GetExtendedDataTypeFormat(\"AmountMST\", Parameters!AX_RenderingCulture.Value)")]
    [InlineData("AmountMST", false, null)]                                 // no parameter to read the culture from
    [InlineData(null, true, null)]                                         // a number without an extended data type
    public async Task A_field_without_a_format_gives_its_total_the_one_of_its_extended_data_type(string? type, bool culture, string? expected)
    {
        // Amount declared by an extension of the table its alias names, Notes by the table, a whole number.
        _folder.AddModel("Pkg", "Model", customizable: true);
        _folder.AddModel("Other", "Ext");
        _folder.WriteTable("Pkg", "Model", "LinesTmp", "Id:String:Num", "Notes:Int:Counter");
        _folder.WriteTable("Other", "Ext", "LinesTmp.Ext", type is null ? "Amount:Real" : "Amount:Real:" + type);
        string xml = TestRdl.AxReportWith("Invoice", TestRdl.AxDataSet("Lines", "Id", "Name", "Amount:System.Double", "Notes:System.Int32"),
            culture ? TestRdl.AxParameter("AX_RenderingCulture") : string.Empty, ("Report", Rdl));
        DesignViewModel design = await OpenFileAsync(_folder.WriteReport("Pkg", "Model", "Invoice", xml));
        string? Format() => design.SelectedItem!.Element.SelectSingleNode(".//*[local-name()='Format']")?.InnerText;

        design.SelectedItem = design.Document!.FindItem("D3");
        Assert.Null(await design.AddTablixTotalAsync(TablixAxis.Row, before: false));
        Assert.Equal(("=Sum(Fields!Amount.Value)", expected), (design.SelectedItem!.TextRuns[0].Value, Format()));
        Assert.Equal(expected ?? string.Empty, design.Properties.Single(p => p.Name.Trim() == "Format").Value);     // the panel shows it, an expression too
        design.SelectedItem = design.Document.FindItem("Lines")!.AsTablix()!.Rows[4][0].Content;
        Assert.Equal(("=Sum(Fields!Notes.Value)", expected is null && !culture ? null : NumberFormats.Of("Counter")), (design.SelectedItem!.TextRuns[0].Value, Format()));

        // The field's own format wins.
        design.Undo();
        design.SelectedItem = design.Document.FindItem("D3");
        Assert.Null(SetValue(design, "N0", "/Format"));
        Assert.Null(await design.AddTablixTotalAsync(TablixAxis.Row, before: false));
        Assert.Equal("N0", Format());
    }

    [Fact]
    public async Task Number_formats_come_from_number_fields_with_an_extended_data_type_only()
    {
        _folder.AddModel("Pkg", "Model");
        _folder.WriteTable("Pkg", "Model", "Tmp", "Qty:Real:Qty", "Dim:Real:Weight", "Status:Enum:Posted", "Name:String:Name", "Plain:Real");
        IReadOnlyDictionary<string, string> formats = await NumberFormats.ReadAsync(_folder.Root,
            ["Tmp.1.Qty", "Tmp.Qty", "tmp.2.qty", "Tmp.1.Dim[2]", "Tmp.1.Status", "Tmp.1.Status:value2Symbol(Status)", "Tmp.1.Name", "Tmp.1.Plain", "Tmp.1.total()", "Gone.1.Qty", "Qty"]);
        Assert.Equal(["Tmp.1.Dim[2]", "Tmp.1.Qty", "tmp.2.qty", "Tmp.Qty"], formats.Keys.Order(StringComparer.OrdinalIgnoreCase));
        Assert.Contains("(\"Weight\", Parameters!AX_RenderingCulture.Value)", formats["Tmp.1.Dim[2]"], StringComparison.Ordinal);
        Assert.Empty(await NumberFormats.ReadAsync(Path.Combine(_folder.Root, "nowhere"), ["Tmp.1.Qty"]));
    }

    [Fact]
    public async Task Nothing_to_total_is_refused_and_a_header_cell_says_Total()
    {
        DesignViewModel design = await OpenAsync();                                // every field a string
        design.SelectedItem = design.Document!.FindItem("H1");
        Assert.Equal("Row 1 of Lines is in no row group: a total goes beside a group.", await design.AddTablixTotalAsync(TablixAxis.Row, before: true));
        design.SelectedItem = design.Document.FindItem("D3");
        Assert.StartsWith("No cell of the group Details shows a numeric field alone or an aggregate: nothing to total.", await design.AddTablixTotalAsync(TablixAxis.Row, before: true), StringComparison.Ordinal);
        Assert.False(design.HasUnsavedChanges);

        design = await OpenAsync(Typed(TestRdl.Report2016(TestRdl.DataSet("Lines", "Id", "Qty"), TestRdl.Tablix("T", "Lines", "=Fields!Id.Value", "=Fields!Qty.Value")), "Qty"));
        design.SelectGroup("Lines");
        Assert.Null(await design.AddTablixTotalAsync(TablixAxis.Row, before: false));
        RdlTablixMember total = design.Document!.FindItem("T")!.AsTablix()!.RowMembers[^1];
        Assert.Equal(("Total", "0.75in", "Before"), (total.HeaderContent!.TextRuns[0].Value, total.HeaderSize, total.KeepWithGroup));
    }

    // "Total (=LABELS!@SYS8, Amount)": the column headers from the outermost, a member without a header as its children alone.
    private static string Headers(IEnumerable<RdlTablixMember> members) => string.Join(", ", members.Select(m =>
        (m.HeaderSize is null ? "" : m.HeaderContent?.TextRuns[0].Value is { Length: > 0 } text ? text : "-") + (m.IsLeaf ? "" : $" ({Headers(m.Children)})")));

    [Fact]
    public async Task A_total_column_sums_each_column_of_the_group_across_it_under_one_Total_header()
    {
        DesignViewModel design = await OpenAsync(Typed(TestRdl.Report2016(TestRdl.DataSet("Lines", "Item", "Month", "Qty", "Amount"), TestRdl.Matrix()), "Qty", "Amount"));
        List<string?> Row(int row) => [.. design.Document!.FindItem("M")!.AsTablix()!.Rows[row].Select(c => c.Content?.TextRuns[0].Value)];
        string Columns() => Headers(design.Document!.FindItem("M")!.AsTablix()!.ColumnMembers);

        design.SelectedItem = design.Document!.FindItem("Amount");
        Assert.Null(await design.AddTablixTotalAsync(TablixAxis.Column, before: false));
        Assert.Equal("=Fields!Month.Value (=LABELS!@SYS8, Note, Amount), Total (=LABELS!@SYS8, Amount)", Columns());            // the text column has no total
        Assert.Equal(["=Sum(Fields!Qty.Value)", "=Fields!Item.Value", "=Fields!Amount.Value", "=Sum(Fields!Qty.Value)", "=Sum(Fields!Amount.Value)"], Row(0));
        Assert.Equal(["Rows", null, null, "", ""], Row(1));                                  // a row of text: nothing to total there
        Assert.Equal(["1in", "0.5in", "1.5in", "1in", "1.5in"], design.Document.FindItem("M")!.AsTablix()!.ColumnWidths);
        Assert.Equal("6.5in", design.Document.FindItem("M")!.Property("Width"));
        Assert.Equal("Added a total after the group ByMonth of M: =Sum(Fields!Qty.Value), =Sum(Fields!Amount.Value).", design.Status);
        Assert.Equal("=Sum(Fields!Qty.Value)", design.SelectedItem!.TextRuns[0].Value);
        // Column members may not be kept with a group: the report would not publish.
        Assert.DoesNotContain("KeepWithGroup", design.Document.FindItem("M")!.Element.SelectSingleNode("*[local-name()='TablixColumnHierarchy']")!.OuterXml, StringComparison.Ordinal);

        design.Undo();
        Assert.False(design.HasUnsavedChanges);
        design.SelectGroup("ByMonth");
        Assert.Null(await design.AddTablixTotalAsync(TablixAxis.Column, before: true));
        Assert.Equal("Total (=LABELS!@SYS8, Amount), =Fields!Month.Value (=LABELS!@SYS8, Note, Amount)", Columns());
        Assert.Equal(["=Sum(Fields!Qty.Value)", "=Sum(Fields!Amount.Value)", "=Sum(Fields!Qty.Value)", "=Fields!Item.Value", "=Fields!Amount.Value"], Row(0));
        design.SelectGroup("ByMonth");
        Assert.Equal("Select a row group, or a cell in one, first.", await design.AddTablixTotalAsync(TablixAxis.Row, before: true));
    }

    [Fact]
    public async Task The_total_column_of_an_outer_group_leaves_out_the_total_columns_beside_its_subgroup()
    {
        DesignViewModel design = await OpenAsync(Typed(TestRdl.Report2016(TestRdl.DataSet("Lines", "Item", "Year", "Month", "Qty", "Amount"), TestRdl.Matrix()), "Qty", "Amount"));
        design.SelectGroup("ByMonth");
        Assert.Null(design.AddTablixGroup(new TablixGroupSpec(TablixAxis.Column, GroupPlacement.Parent, "ByYear", "=Fields!Year.Value", Header: true)));
        design.SelectGroup("ByMonth");
        Assert.Null(await design.AddTablixTotalAsync(TablixAxis.Column, before: false));
        int before = design.Document!.FindItem("M")!.AsTablix()!.ColumnWidths.Count;

        design.SelectGroup("ByYear");
        Assert.Null(await design.AddTablixTotalAsync(TablixAxis.Column, before: false));
        RdlTablix matrix = design.Document.FindItem("M")!.AsTablix()!;
        Assert.Equal(2, matrix.ColumnWidths.Count - before);                                 // Qty and Amount, not the months' totals again
        Assert.Equal(matrix.ColumnLeaves.Count, matrix.ColumnWidths.Count);
        Assert.EndsWith(" (=LABELS!@SYS8, Note, Amount), Total (=LABELS!@SYS8, Amount)), Total (=LABELS!@SYS8, Amount)", Headers(matrix.ColumnMembers), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_total_column_needs_a_column_group()
    {
        DesignViewModel design = await OpenAsync(Typed(Rdl, "Amount"));
        design.SelectedItem = design.Document!.FindItem("D3");
        Assert.Equal("Column 3 of Lines is in no column group: a total goes beside a group.", await design.AddTablixTotalAsync(TablixAxis.Column, before: true));
        design.SelectGroup("Details");
        Assert.Equal("Select a column group, or a cell in one, first.", await design.AddTablixTotalAsync(TablixAxis.Column, before: true));
        Assert.False(design.HasUnsavedChanges);
    }

    [Fact]
    public async Task Each_entry_of_a_group_s_lists_can_be_taken_away_its_details_and_the_add_rows_not()
    {
        DesignViewModel design = await OpenGroupAsync();
        Assert.Null(Edit(design, "Add group on", "=Fields!Id.Value"));
        Assert.Null(Edit(design, "Add sort", "=Fields!Name.Value"));
        Assert.Null(Edit(design, "Add filter", "=Fields!Amount.Value"));          // waits for its value
        Assert.Null(Edit(design, "Add variable", "Shown"));
        Assert.Equal(["Group on 1", "Sort 1", "Filter 1", "Variable 1"], design.Properties.Where(r => r.CanRemove).Select(r => r.Name));

        foreach (string entry in new[] { "Filter 1", "Sort 1", "Variable 1", "Group on 1" }) Assert.Null(Edit(design, entry, string.Empty));
        Assert.DoesNotContain(design.Properties, r => r.CanRemove);
        Assert.Equal("Row group (details) of Lines", Row(design, "Kind").Value);
    }
}
