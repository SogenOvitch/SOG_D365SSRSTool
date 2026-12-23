using D365KnowledgeBase.Reports;
using D365SSRSTool.Contracts;
using D365SSRSTool.Core.Catalog;
using D365SSRSTool.Core.Design;
using D365SSRSTool.Core.ViewModels;

namespace D365SSRSTool.Tests;

/// <summary>
/// Fields and parameters dropped from the report data onto the design: into a tablix cell (with its header), or as a
/// new textbox where they land; each one undo step; refused where nothing can show them.
/// </summary>
public sealed class DesignDropTests : IDisposable
{
    private readonly FakePackagesFolder _folder = new();

    // Body: the tablix Grid on Lines (header Head over A and B), a rectangle Frame (2in, 2in) at 1.5in / 0.25in, a
    // textbox Twice with two runs. Page header (1in) with Title. Parameter Company.
    private static readonly string Rdl = TestRdl.Report2016(
        TestRdl.DataSet("Lines", "Id", "CustAccount", "Amount") + TestRdl.DataSet("Totals", "Total"),
        TestRdl.Tablix("Grid", "Lines", "", "=Fields!Amount.Value").Replace("<Value>Title</Value>", "<Value />") +
        "<Rectangle Name=\"Frame\"><ReportItems>" + TestRdl.Textbox("Inside", "x", "0in", "0in", "0.5in", "0.25in") + "</ReportItems>" +
        TestRdl.Position("1.5in", "0.25in", "2in", "2in") + "</Rectangle>" +
        TestRdl.Textbox("Twice", "a", "3.75in", "4in", "1in", "0.25in").Replace("</TextRun></TextRuns>", "</TextRun><TextRun><Value>b</Value></TextRun></TextRuns>"),
        TestRdl.Textbox("Title", "Invoice", "0in", "0in", "2in", "0.3in"),
        TestRdl.Parameter("Company"));

    public void Dispose() => _folder.Dispose();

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

    private static DataNode Field(DesignViewModel design, string dataSet, string name) =>
        design.Data.Single(n => n.Kind == DataNodeKind.Folder && n.DataSet == dataSet).Children.Single(f => f.Name == name);

    private static DataNode Parameter(DesignViewModel design, string name) =>
        design.Data.SelectMany(n => n.Children).Single(n => n.Kind == DataNodeKind.Parameter && n.Name == name);

    // The centre of an item on the design, in inches.
    private static (double X, double Y) Centre(DesignViewModel design, string item)
    {
        LayoutRect r = design.Layout!.Find(design.Document!.FindItem(item)!)!.Rect.Normalized;
        return (r.X + r.Width / 2, r.Y + r.Height / 2);
    }

    private static string Value(DesignViewModel design, string item) => design.Document!.FindItem(item)!.TextRuns[0].Value;

    [Fact]
    public async Task A_field_dropped_on_a_detail_cell_fills_it_and_its_empty_header()
    {
        DesignViewModel design = await OpenAsync();
        (double x, double y) = Centre(design, "A");

        DataDrop target = design.DropTarget(Field(design, "Lines", "CustAccount"), x, y)!;
        Assert.Equal("A: =Fields!CustAccount.Value; header Head: Cust Account", target.Description);
        Assert.False(design.HasUnsavedChanges);                                  // only shown

        Assert.Null(design.DropData(Field(design, "Lines", "CustAccount"), x, y));

        Assert.Equal(("=Fields!CustAccount.Value", "Cust Account"), (Value(design, "A"), Value(design, "Head")));
        Assert.Equal("A", design.SelectedItem?.Name);
        Assert.Equal("A now shows =Fields!CustAccount.Value; its header Head reads \"Cust Account\".", design.Status);
        Assert.Single(design.Data.SelectMany(n => n.Children).Single(n => n.Name == "CustAccount").Uses);

        design.Undo();                                                           // one step: both cells back
        Assert.Equal((string.Empty, string.Empty), (Value(design, "A"), Value(design, "Head")));
    }

    [Fact]
    public async Task A_field_of_another_dataset_is_read_from_its_first_row()
    {
        DesignViewModel design = await OpenAsync();
        (double x, double y) = Centre(design, "B");

        Assert.Null(design.DropData(Field(design, "Totals", "Total"), x, y));

        Assert.Equal("=First(Fields!Total.Value, \"Totals\")", Value(design, "B"));
        Assert.Equal(string.Empty, Value(design, "Head"));                       // a covered cell above B: no header
    }

    [Fact]
    public async Task A_field_dropped_at_a_column_edge_adds_a_column_with_its_value_and_header()
    {
        // The table Lines at the top of the body (1in down): columns 1in, 1.5in, 2in; header H1.., details D1.., N1 (2 columns).
        DesignViewModel design = await OpenAsync(TestRdl.Report2016(TestRdl.DataSet("Lines", "Id", "Name", "Amount", "Notes"), TestRdl.LinesTable(),
                                                                    TestRdl.Textbox("Title", "Invoice", "0in", "0in", "2in", "0.3in")));
        DataNode notes = Field(design, "Lines", "Notes");
        Assert.Equal("D2: =Fields!Notes.Value", design.DropTarget(notes, 1.75, 1.35)!.Description);
        DataDrop edge = design.DropTarget(notes, 2.48, 1.35)!;
        Assert.Equal("New column right of column 2 in Lines: =Fields!Notes.Value; header: Notes", edge.Description);
        Assert.Equal(2.47, edge.Target.X, 6);

        Assert.Null(design.DropData(notes, 2.48, 1.35));
        RdlTablix lines = design.Document!.FindItem("Lines")!.AsTablix()!;
        Assert.Equal(["1in", "1.5in", "1.5in", "2in"], lines.ColumnWidths);
        Assert.Equal(("Notes", "=Fields!Notes.Value"), (lines.Rows[0][2].Content!.TextRuns[0].Value, lines.Rows[1][2].Content!.TextRuns[0].Value));
        Assert.Equal(lines.Rows[1][2].Content!.Name, design.SelectedItem!.Name);
        Assert.Equal("Notes dropped as column 3 of Lines", design.History.UndoTitle);

        Assert.Equal("New column left of column 1 in Lines: =Fields!Id.Value; header: Id", design.DropTarget(Field(design, "Lines", "Id"), 0.02, 1.1)!.Description);
        design.Undo();
        Assert.Equal(3, design.Document.FindItem("Lines")!.AsTablix()!.ColumnWidths.Count);
    }

    [Fact]
    public async Task A_field_dropped_beside_the_items_becomes_a_textbox_named_after_it()
    {
        DesignViewModel design = await OpenAsync();
        DataNode amount = Field(design, "Lines", "Amount");
        double y = 1 + 3.4;                                                      // the body starts under the 1in page header

        Assert.Equal("New textbox Amount in Body: =First(Fields!Amount.Value, \"Lines\")", design.DropTarget(amount, 4.51, y)!.Description);
        Assert.Null(design.DropData(amount, 4.51, y));
        Assert.Null(design.DropData(amount, 0.1, 1 + 0.1));

        RdlReportItem first = design.Document!.FindItem("Amount")!, second = design.Document.FindItem("Amount1")!;
        Assert.Equal(("4.5in", "3.40625in", "1in", "0.25in"), (first.Left, first.Top, first.Width, first.Height));    // snapped to 1/32 in
        Assert.Equal("=First(Fields!Amount.Value, \"Lines\")", first.TextRuns[0].Value);
        Assert.Equal(RdlArea.Body, second.Area);
        Assert.Equal("Amount1", design.SelectedItem?.Name);
        Assert.Equal("Added Textbox Amount1 to Body: =First(Fields!Amount.Value, \"Lines\").", design.Status);
    }

    [Fact]
    public async Task A_parameter_dropped_in_the_page_header_or_a_rectangle_lands_there()
    {
        DesignViewModel design = await OpenAsync();
        DataNode company = Parameter(design, "Company");
        (double x, double y) = Centre(design, "Frame");

        Assert.Equal((string?)null, design.DropData(company, 3, 0.5));
        Assert.Equal((string?)null, design.DropData(Field(design, "Lines", "Id"), x, y));

        // Company1: the report parameter holds the name Company (a field's name is free for its textbox).
        RdlReportItem header = design.Document!.FindItem("Company1")!, inFrame = design.Document.FindItem("Id")!;
        Assert.Equal((RdlArea.PageHeader, "=Parameters!Company.Value", "3in", "0.5in"), (header.Area, header.TextRuns[0].Value, header.Left, header.Top));
        Assert.Equal("Frame", inFrame.Parent?.Name);                             // inside the rectangle, placed from its corner
        Assert.Equal(("1in", "1in", "=First(Fields!Id.Value, \"Lines\")"), (inFrame.Left, inFrame.Top, inFrame.TextRuns[0].Value));
    }

    [Fact]
    public async Task A_textbox_outside_a_data_region_gets_the_value_and_says_so_when_it_already_has_it()
    {
        DesignViewModel design = await OpenAsync();
        DataNode company = Parameter(design, "Company");
        (double x, double y) = Centre(design, "Title");

        Assert.Equal("Title: =Parameters!Company.Value", design.DropTarget(company, x, y)!.Description);
        Assert.Null(design.DropData(company, x, y));
        Assert.Equal("=Parameters!Company.Value", Value(design, "Title"));

        Assert.Null(design.DropData(company, x, y));
        Assert.Equal("Title already shows =Parameters!Company.Value.", design.Status);
        design.Undo();
        Assert.Equal("Invoice", Value(design, "Title"));                       // the second drop recorded nothing
    }

    [Fact]
    public async Task Where_nothing_can_show_it_the_drop_is_refused()
    {
        DesignViewModel design = await OpenAsync();
        DataNode id = Field(design, "Lines", "Id");
        (double x, double y) = Centre(design, "Twice");

        Assert.Null(design.DropTarget(id, x, y));
        Assert.Equal("Twice holds 2 text runs: edit its value instead.", design.DropData(id, x, y));
        Assert.Equal("Drag a field, a parameter or a dataset onto the design.", design.DropData(design.Data.Single(n => n.Kind == DataNodeKind.Folder && !n.IsDataSet), 1, 2));
        Assert.Equal("Drop it on the page header, the body or the page footer.", design.DropData(id, 7, 2));
        Assert.False(design.HasUnsavedChanges);
    }
}
