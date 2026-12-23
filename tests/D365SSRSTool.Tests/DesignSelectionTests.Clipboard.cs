using System.Xml;
using D365KnowledgeBase.Reports;
using D365SSRSTool.Contracts;
using D365SSRSTool.Core.Catalog;
using D365SSRSTool.Core.Design;
using D365SSRSTool.Core.ViewModels;

namespace D365SSRSTool.Tests;

/// <summary>
/// Copy, cut and paste: copies beside the items, named anew with the expressions following; into a rectangle or another
/// report; refused where they cannot go.
/// </summary>
public sealed partial class DesignSelectionTests
{
    // Another report: the dataset Totals only, no parameter, the textbox Note.
    private async Task<DesignViewModel> OpenOtherAsync()
    {
        string rdl = TestRdl.Report2016(TestRdl.DataSet("Totals", "Total"), TestRdl.Textbox("Note", "n", "0in", "0in", "1in", "0.25in"));
        string path = _folder.WriteReport("Pkg", "Model", "Other", TestRdl.AxReport("Other", ("Report", rdl)));
        var design = new DesignViewModel(new LabelTextService((_, _) => _ => null))
        {
            PackagesFolder = _folder.Root,
            ValidateRdl = (_, _) => Task.FromResult(new ValidateResponse { Schema = RdlNamespaces.Rdl2016 }),
        };
        await design.OpenAsync(new ReportEntry("Other", "Model", "Pkg", path));
        return design;
    }

    private static string Copy(DesignViewModel design, params string[] names)
    {
        design.Select(Item(design, names[0]));
        foreach (string name in names.Skip(1)) design.Select(Item(design, name), ItemSelection.Toggle);
        return design.CopySelection()!;
    }

    [Fact]
    public async Task Pasted_copies_land_beside_the_items_named_anew_with_their_expressions_following()
    {
        DesignViewModel design = await OpenAsync();
        string clip = Copy(design, "C", "E");
        Assert.Equal("Copied 2 items: C, E.", design.Status);

        Assert.Null(design.Paste(clip));
        Assert.Equal(["C1", "E1"], Names(design));
        Assert.Equal(("0.125in", "2.625in"), (Text(design, "C1", "Left"), Text(design, "C1", "Top")));
        Assert.Equal(("0.125in", "3.375in"), (Text(design, "E1", "Left"), Text(design, "E1", "Top")));
        Assert.Equal("=ReportItems!C1.Value", Item(design, "E1").TextRuns[0].Value);         // reads its own copy of C
        Assert.Equal("=ReportItems!C.Value", Item(design, "E").TextRuns[0].Value);
        Assert.Equal("Pasted C1, E1 into Body. Named anew: C as C1, E as E1.", design.Status);
        Assert.Equal("2 items pasted", design.History.UndoTitle);
        Assert.NotNull(Node(design.Outline, "E1"));
        Assert.DoesNotContain(Item(design, "C1").Element.SelectNodes("descendant-or-self::*/@*")!.Cast<XmlAttribute>(),   // no declaration the root makes
                              a => a.NamespaceURI == "http://www.w3.org/2000/xmlns/");

        Assert.Null(design.Paste(clip));                                                      // past C and C1: a step further
        Assert.Equal(("0.25in", "2.75in"), (Text(design, "C2", "Left"), Text(design, "C2", "Top")));

        design.Undo();
        Assert.Null(design.Document!.FindItem("C2"));
        Assert.Null(Node(design.Outline, "C2"));
    }

    [Fact]
    public async Task A_paste_at_a_point_goes_into_the_rectangle_there_and_a_cut_pastes_back_in_place()
    {
        DesignViewModel design = await OpenAsync();
        string clip = Copy(design, "D");
        Assert.Null(design.Paste(clip, 2.0, 2.6));                                            // Panel: (0, 2) on the design
        RdlReportItem copy = design.SelectedItem!;
        Assert.Equal(("D4", "Panel"), (copy.Name, copy.Parent!.Name));                         // D1..D3: the table's cells
        Assert.Equal(("2in", "0.59375in"), (copy.Left, copy.Top));                            // snapped to 1/32in

        clip = Copy(design, "A", "B");
        Assert.NotNull(design.CutSelection());
        Assert.Equal("Cut 2 items: A, B.", design.Status);
        Assert.Null(design.Document!.FindItem("A"));
        Assert.Null(design.Paste(clip));                                                      // nothing selected: where they were
        Assert.Equal("Pasted A, B into Panel.", design.Status);
        Assert.Equal(("0.25in", "0.25in"), (Text(design, "A", "Left"), Text(design, "A", "Top")));
    }

    [Fact]
    public async Task A_table_copied_keeps_its_shape_its_names_and_groups_numbered_anew()
    {
        DesignViewModel design = await OpenAsync();
        string clip = Copy(design, "Lines");
        Assert.Null(design.Paste(clip, 4.75, 1.25));
        RdlReportItem copy = design.SelectedItem!;
        Assert.Equal(("Lines1", "Lines"), (copy.Name, copy.DataSetName));
        Assert.Equal(("4.75in", "0.25in"), (copy.Left, copy.Top));
        Assert.Equal("Details1", ((XmlElement)copy.Element.SelectSingleNode(".//*[local-name()='Group']")!).GetAttribute("Name"));
        Assert.Equal(8, copy.Element.SelectNodes(".//*[local-name()='Textbox']")!.Count);
        Assert.Equal(["H4", "H5", "H6"], copy.Element.SelectNodes(".//*[local-name()='TablixRow'][1]//*[local-name()='Textbox']/@Name")!
                                                  .Cast<XmlAttribute>().Select(a => a.Value));
        Assert.Equal("Lines1 pasted", design.History.UndoTitle);
    }

    [Fact]
    public async Task A_cell_item_is_copied_at_its_cell_size_and_not_cut()
    {
        DesignViewModel design = await OpenAsync();
        design.Select(Item(design, "D3"));
        string clip = design.CutSelection()!;
        Assert.Equal("Copied, not cut: D3 fills a tablix cell: a cell is never empty, edit its value instead.", design.Status);

        Assert.Null(design.Paste(clip, 4.75, 3.0));
        RdlReportItem copy = design.SelectedItem!;
        Assert.Equal(("2in", "0.2in"), (copy.Width, copy.Height));
        Assert.Equal("=Fields!Amount.Value", copy.TextRuns[0].Value);
    }

    [Fact]
    public async Task Another_report_takes_the_items_under_their_names_when_it_has_what_they_read()
    {
        DesignViewModel design = await OpenAsync();
        DesignViewModel other = await OpenOtherAsync();

        Assert.Null(other.Paste(Copy(design, "C")));
        Assert.Equal(["C"], Names(other));                                                     // free there: kept
        other.Undo();                                                                          // C gone: E reads an item the report has not
        Assert.Equal("Not pasted: the items read what this report has not: item C. Add it first.", other.Paste(Copy(design, "E")));
        Assert.Equal("Not pasted: the items read what this report has not: dataset Lines. Add it first.", other.Paste(Copy(design, "Lines")));
    }

    [Fact]
    public async Task A_report_whose_datasets_and_parameters_are_on_its_report_element_takes_what_reads_them()
    {
        // As D365 stores them: the design's RDL lists no dataset and no parameter, the report element does.
        DesignViewModel design = await OpenAsync();
        string table = Copy(design, "Lines"), company = Copy(design, "Logo");
        string rdl = TestRdl.Report2016(string.Empty, TestRdl.Textbox("Note", "=Parameters!Company.Value", "0in", "0in", "1in", "0.25in"));
        string path = _folder.WriteReport("Pkg", "Model", "Stored",
                                          TestRdl.AxReportWith("Stored", TestRdl.AxDataSet("Lines", "Id"), TestRdl.AxParameter("Company"), ("Report", rdl)));
        var stored = new DesignViewModel(new LabelTextService((_, _) => _ => null)) { PackagesFolder = _folder.Root };
        await stored.OpenAsync(new ReportEntry("Stored", "Model", "Pkg", path));

        Assert.Null(stored.Paste(table, 2, 1));
        Assert.Equal("Lines", stored.SelectedItem!.DataSetName);
        Item(design, "Logo").TextRuns[0].Element.SelectSingleNode("*[local-name()='Value']")!.InnerText = "=Parameters!Missing.Value";
        Assert.Equal("Not pasted: the items read what this report has not: parameter Missing. Add it first.", stored.Paste(Copy(design, "Logo")));
        Assert.Null(stored.Paste(company, 0.5, 0.5));
    }

    [Fact]
    public async Task One_item_pasted_onto_a_cell_takes_the_place_of_its_item()
    {
        DesignViewModel design = await OpenAsync();
        string c = Copy(design, "C");
        Assert.Null(design.Paste(c, 0.5, 1.35));                        // on D1 (the body starts 1in down)
        Assert.Null(design.Document!.FindItem("D1"));
        RdlReportItem pasted = Assert.Single(design.SelectedItems);
        Assert.Equal("C1", pasted.Name);
        Assert.Equal("CellContents", pasted.Element.ParentNode!.LocalName);
        Assert.Null(pasted.Top);
        Assert.True(design.Layout!.Find(pasted)!.InCell);
        Assert.Equal("Pasted C1 into the cell of D1, in its place (Undo brings it back). Named anew: C as C1.", design.Status);
        design.Undo();
        Assert.NotNull(design.Document.FindItem("D1"));
        Assert.Null(design.Document.FindItem("C1"));

        design.Select(Item(design, "D2"));                               // Ctrl+V on a cell's item selected
        Assert.Null(design.Paste(c));
        Assert.Equal("C1", design.SelectedItem!.Name);
        Assert.Null(design.Document.FindItem("D2"));
    }

    [Fact]
    public async Task A_paste_is_refused_where_it_cannot_go()
    {
        DesignViewModel design = await OpenAsync();
        string table = Copy(design, "Lines");
        Assert.Equal("Lines is a data region: SSRS takes none in the page header.", design.Paste(table, 3, 0.5));
        string two = Copy(design, "C", "D");
        Assert.Equal("H1 fills a tablix cell, which holds one item: copy one item, or paste into a rectangle or on empty space.", design.Paste(two, 0.5, 1.1));
        Assert.Equal("The clipboard holds no report items copied in this tool.", design.Paste("Textbox1"));

        design.Select(Item(design, "D1"));
        Assert.Equal("D1 fills a tablix cell, which holds one item: copy one item, or paste into a rectangle or on empty space.", design.Paste(two));
        Assert.False(design.History.CanUndo);
    }

    [Fact]
    public void Renames_follow_report_items_and_scopes_in_expressions_and_name_elements()
    {
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["Details"] = "Details1", ["C"] = "C1" };
        Assert.Equal("=Sum(Fields!Qty.Value, \"Details1\") + ReportItems!C1.Value & \"x\" & Fields!C.Value",
                     RdlRenames.InExpression("=Sum(Fields!Qty.Value, \"details\") + ReportItems!C.Value & \"x\" & Fields!C.Value", names));

        var xml = new XmlDocument();
        xml.LoadXml("<Textbox><Visibility><ToggleItem>C</ToggleItem></Visibility><Value>C</Value><Hidden>=ReportItems!C.Value</Hidden></Textbox>");
        RdlRenames.Under(xml.DocumentElement!, names);
        Assert.Equal("<Textbox><Visibility><ToggleItem>C1</ToggleItem></Visibility><Value>C</Value><Hidden>=ReportItems!C1.Value</Hidden></Textbox>",
                     xml.OuterXml);
    }
}
