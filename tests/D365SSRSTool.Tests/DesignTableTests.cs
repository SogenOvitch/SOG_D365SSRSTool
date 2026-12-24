using System.Xml;
using D365KnowledgeBase.Reports;
using D365SSRSTool.Contracts;
using D365SSRSTool.Core.Catalog;
using D365SSRSTool.Core.Design;
using D365SSRSTool.Core.ViewModels;

namespace D365SSRSTool.Tests;

/// <summary>
/// A dataset dropped on the design becomes a table, after its fields are ticked: in D365's shape, headers from the
/// fields' captions, the report's font; one undo step; refused where a table cannot go.
/// </summary>
public sealed class DesignTableTests : IDisposable
{
    private readonly FakePackagesFolder _folder = new();

    private const string Look = "<FontFamily>Segoe UI</FontFamily><FontSize>8pt</FontSize>";

    // Body (6.5in x 4in): the table Lines at the top (its cell N3 a rectangle Slot), the textboxes Title (1in down) and
    // Footer (3.5in down) in Segoe UI 8pt; a page header (1in) with Logo. Datasets Lines and Totals, of the report
    // element: Name has a label caption, Amount a text, Id none.
    private static readonly string Rdl = TestRdl.Report2016(
        TestRdl.DataSet("Lines", "Id", "Name", "Amount", "Notes") + TestRdl.DataSet("Totals", "Total"),
        TestRdl.LinesTable().Replace(TestRdl.Box("N3", ""), "<Rectangle Name=\"Slot\"><KeepTogether>true</KeepTogether><Style /></Rectangle>", StringComparison.Ordinal) +
        TestRdl.Textbox("Title", "Invoice", "1in", "0in", "2in", "0.25in", runStyle: Look) +
        TestRdl.Textbox("Footer", "x", "3.5in", "0in", "1in", "0.25in", runStyle: Look),
        TestRdl.Textbox("Logo", "x", "0in", "0in", "1in", "0.25in"));

    private static readonly string DataSets =
        TestRdl.AxDataSet("Lines", "Id", "Name", "Amount:System.Double", "Notes")
            .Replace("<Alias>LinesTmp.1.Id</Alias><Caption>@SYS1</Caption>", "<Alias>LinesTmp.1.Id</Alias>", StringComparison.Ordinal)
            .Replace("<Alias>LinesTmp.1.Amount</Alias><Caption>@SYS1</Caption>", "<Alias>LinesTmp.1.Amount</Alias><Caption>Net amount</Caption>", StringComparison.Ordinal) +
        TestRdl.AxDataSet("Totals", "Total");

    public void Dispose() => _folder.Dispose();

    private async Task<DesignViewModel> OpenAsync(string? rdl = null)
    {
        _folder.AddModel("Pkg", "Model", customizable: true);
        string path = _folder.WriteReport("Pkg", "Model", "Invoice", TestRdl.AxReportWith("Invoice", DataSets, string.Empty, ("Report", rdl ?? Rdl)));
        var design = new DesignViewModel(new LabelTextService((_, _) => _ => null))
        {
            PackagesFolder = _folder.Root,
            ValidateRdl = (_, _) => Task.FromResult(new ValidateResponse { Schema = RdlNamespaces.Rdl2016 }),
        };
        await design.OpenAsync(new ReportEntry("Invoice", "Model", "Pkg", path));
        return design;
    }

    private static DataNode DataSet(DesignViewModel design, string name) => design.Data.Single(n => n.IsDataSet && n.Name == name);

    // A point of the body, inches from its top left corner, on the design.
    private static (double X, double Y) Body(DesignViewModel design, double x, double y)
    {
        LayoutRect body = design.Layout!.Bands.Single(b => b.Area == RdlArea.Body).Rect;
        return (body.X + x, body.Y + y);
    }

    private static (double X, double Y) Centre(DesignViewModel design, string item)
    {
        LayoutRect r = design.Layout!.Find(design.Document!.FindItem(item)!)!.Rect.Normalized;
        return (r.X + r.Width / 2, r.Y + r.Height / 2);
    }

    private static string[] Children(XmlNode element) => element.ChildNodes.OfType<XmlElement>().Select(e => e.LocalName).ToArray();

    [Fact]
    public async Task A_dataset_dropped_asks_for_its_fields_then_adds_a_table_as_D365_holds_them()
    {
        DesignViewModel design = await OpenAsync();
        (double x, double y) = Body(design, 0.5, 2.5);
        TableDraft? asked = null;
        design.TableRequested += (_, draft) => asked = draft;

        Assert.Equal("New table on Lines in Body: choose its fields", design.DropTarget(DataSet(design, "Lines"), x, y)!.Description);
        Assert.Null(design.DropData(DataSet(design, "Lines"), x, y));

        Assert.NotNull(asked);
        Assert.Equal(("Lines", "Body", "table1", 6.0), (asked.DataSet, asked.Where, asked.Name, asked.Room));
        Assert.Equal(["Id", "=Labels!@SYS1", "Net amount", "=Labels!@SYS1"], asked.Fields.Select(f => f.Header));
        Assert.Equal("Choose the fields of the table table1 on Lines.", design.Status);
        Assert.False(design.HasUnsavedChanges);

        var dialog = new TableDraftViewModel(design, asked);
        dialog.Tick(["Name", "Id"]);
        Assert.Equal(["Name", "Id"], dialog.Chosen);
        Assert.Equal(["2", "1", "", ""], dialog.Fields.Select(f => f.Column));
        Assert.Equal("2 columns, 2in wide.", dialog.Summary);
        Assert.True(dialog.Add());

        Assert.Equal("Added the table table1 on Lines to Body: 2 columns (Name, Id).", design.Status);
        Assert.Equal("table1", design.SelectedItem?.Name);
        RdlReportItem item = design.Document!.FindItem("table1")!;
        Assert.Equal(("Lines", "2.5in", "0.5in", "0.5in", "2in"), (item.DataSetName, item.Top, item.Left, item.Height, item.Width));
        Assert.Equal(["TablixBody", "TablixColumnHierarchy", "TablixRowHierarchy", "DataSetName", "Top", "Left", "Height", "Width", "Style"], Children(item.Element));

        RdlTablix table = item.AsTablix()!;
        Assert.Equal([true, false], table.RowMembers.Select(m => m.IsStatic));
        Assert.Equal(("After", "table1_Details_Group"), (table.RowMembers[0].KeepWithGroup, table.RowMembers[1].GroupName));
        Assert.Equal(["Group", "TablixMembers", "DataElementName", "DataElementOutput", "KeepTogether"], Children(table.RowMembers[1].Element));
        Assert.Equal(["Textbox1", "Textbox2"], table.Rows[0].Select(c => c.Content!.Name));
        Assert.Equal(["=Labels!@SYS1", "Id"], table.Rows[0].Select(c => c.Content!.TextRuns[0].Value));
        Assert.Equal(["Name", "Id"], table.Rows[1].Select(c => c.Content!.Name));         // detail cells named after their fields
        Assert.Equal(["=Fields!Name.Value", "=Fields!Id.Value"], table.Rows[1].Select(c => c.Content!.TextRuns[0].Value));
        XmlElement headerRun = table.Rows[0][0].Content!.TextRuns[0].Element;
        Assert.Equal("Segoe UI|8pt|Bold", string.Join("|", headerRun.SelectNodes("*[local-name()='Style']/*")!.Cast<XmlElement>().Select(e => e.InnerText)));

        design.Undo();
        Assert.Null(design.Document.FindItem("table1"));
        Assert.False(design.HasUnsavedChanges);
    }

    [Fact]
    public async Task A_table_goes_into_a_rectangle_of_a_cell_on_the_same_dataset_only()
    {
        DesignViewModel design = await OpenAsync();
        (double x, double y) = Centre(design, "Slot");

        Assert.Null(design.NewTableDraft(DataSet(design, "Totals"), x, y, out string? refusal));
        Assert.Equal("Slot is inside a data region on Lines: a table there reads Lines too. Drop Totals outside it.", refusal);
        // A details row is one record: SSRS refuses a group inside it when the report is published.
        Assert.Null(design.NewTableDraft(DataSet(design, "Lines"), x, y, out refusal));
        Assert.StartsWith("A table groups its data, and Slot is in the details group Details", refusal, StringComparison.Ordinal);

        design = await OpenAsync(Rdl.Replace("<Group Name=\"Details\" />",
            "<Group Name=\"ById\"><GroupExpressions><GroupExpression>=Fields!Id.Value</GroupExpression></GroupExpressions></Group>", StringComparison.Ordinal));
        TableDraft draft = design.NewTableDraft(DataSet(design, "Lines"), x, y, out _)!;
        Assert.Equal("Slot", draft.Where);
        Assert.Null(design.AddTable(draft, "Nested", ["Amount"]));
        Assert.Equal("Slot", design.Document!.FindItem("Nested")!.Parent?.Name);
        Assert.Equal("Net amount", design.Document.FindItem("Textbox1")!.TextRuns[0].Value);
        Assert.Equal("=Fields!Amount.Value", design.Document.FindItem("Amount")!.TextRuns[0].Value);
    }

    [Fact]
    public async Task Where_a_table_cannot_go_or_what_it_cannot_be_called_is_refused()
    {
        DesignViewModel design = await OpenAsync();
        (double cellX, double cellY) = Centre(design, "D2");
        Assert.Equal("D2 fills a tablix cell: drop the table on a rectangle or on empty space.", design.DropData(DataSet(design, "Lines"), cellX, cellY));
        Assert.Null(design.DropTarget(DataSet(design, "Lines"), cellX, cellY));
        LayoutRect header = design.Layout!.Bands.Single(b => b.Area == RdlArea.PageHeader).Rect;
        Assert.Equal("A table goes in the body: SSRS takes no data region in the page header.",
                     design.DropData(DataSet(design, "Lines"), header.X + 3, header.Y + 0.5));

        (double x, double y) = Body(design, 5.5, 2.5);
        TableDraft draft = design.NewTableDraft(DataSet(design, "Lines"), x, y, out _)!;
        Assert.Equal("Tick the fields the table shows.", design.AddTable(draft, "table1", []));
        Assert.Equal("\"1st\" is not a name: a letter first, then letters, digits or _.", design.AddTable(draft, "1st", ["Id"]));
        Assert.Equal("The name Lines is already used in this report.", design.AddTable(draft, "Lines", ["Id"]));
        Assert.Equal("Lines has no field Nope.", design.AddTable(draft, "table1", ["Nope"]));
        Assert.False(design.HasUnsavedChanges);

        var dialog = new TableDraftViewModel(design, draft);
        dialog.AllCommand.Execute(null);
        Assert.Equal("4 columns, 4in wide: wider than the 1in left in Body.", dialog.Summary);
        Assert.True(dialog.Add());
        Assert.Contains(" The body is now 9.5in wide to hold it. Body 9.5in + margins 0in = 9.5in of a page 8.5in wide: 1in too wide.", design.Status);
        dialog.NoneCommand.Execute(null);
        Assert.Empty(dialog.Chosen);

        dialog.Filter = "AM";                                                    // name or header, any case
        Assert.Equal(["Name", "Amount"], dialog.Fields.Where(dialog.Shows).Select(f => f.Name));
        dialog.AllCommand.Execute(null);
        Assert.Equal(["Name", "Amount"], dialog.Chosen);
        dialog.Filter = "Id";
        Assert.Equal(["Id", "Name", "Amount"], dialog.Fields.Where(dialog.Shows).Select(f => f.Name));   // ticked ones stay
    }
}
