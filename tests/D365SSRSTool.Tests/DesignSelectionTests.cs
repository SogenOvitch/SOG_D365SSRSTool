using D365KnowledgeBase.Reports;
using D365SSRSTool.Contracts;
using D365SSRSTool.Core.Catalog;
using D365SSRSTool.Core.Design;
using D365SSRSTool.Core.ViewModels;

namespace D365SSRSTool.Tests;

/// <summary>
/// Several items selected at once: Ctrl+click and the rubber band, the outline marking them; moved, removed and their
/// shared properties set as one undo step each.
/// </summary>
public sealed partial class DesignSelectionTests : IDisposable
{
    private readonly FakePackagesFolder _folder = new();

    // Page header (1in) with Logo, reading the parameter Company; on the design the body starts 1in down. Body (6.5in x
    // 4in): the table Lines at the top (0.65in high, cells H1.., D1.., N1..), the rectangle Panel (1in down, 3in x 1in)
    // holding A and B, the textboxes C and D side by side (2.5in down, D bold), E reading C, and a line Rule.
    private static readonly string Body =
        TestRdl.LinesTable() +
        "<Rectangle Name=\"Panel\"><ReportItems>" +
        TestRdl.Textbox("A", "a", "0.25in", "0.25in", "1in", "0.25in") +
        TestRdl.Textbox("B", "b", "0.25in", "1.5in", "1in", "0.25in") +
        "</ReportItems><KeepTogether>true</KeepTogether><Top>1in</Top><Left>0in</Left><Height>1in</Height><Width>3in</Width><Style /></Rectangle>" +
        TestRdl.Textbox("C", "c", "2.5in", "0in", "1in", "0.25in") +
        TestRdl.Textbox("D", "d", "2.5in", "2in", "1in", "0.25in", runStyle: "<FontWeight>Bold</FontWeight>") +
        TestRdl.Textbox("E", "=ReportItems!C.Value", "3.25in", "0in", "1in", "0.25in") +
        "<Line Name=\"Rule\"><Top>3in</Top><Left>4in</Left><Height>0in</Height><Width>2in</Width><Style><Border><Style>Solid</Style></Border></Style></Line>";

    private static readonly string Rdl = TestRdl.Report2016(TestRdl.DataSet("Lines", "Id", "Name", "Amount", "Notes"), Body,
                                                            TestRdl.Textbox("Logo", "=Parameters!Company.Value", "0in", "0in", "1in", "0.25in"), TestRdl.Parameter("Company"));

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

    private static RdlReportItem Item(DesignViewModel design, string name) => design.Document!.FindItem(name)!;

    private static string[] Names(DesignViewModel design) => design.SelectedItems.Select(i => i.Name).ToArray();

    private static string? Text(DesignViewModel design, string item, string property) => Item(design, item).Property(property);

    private static PropertyRow Row(DesignViewModel design, string name) => design.Properties.First(p => p.Name.Trim() == name);

    private static OutlineNode? Node(IEnumerable<OutlineNode> nodes, string title) =>
        nodes.Select(n => n.Title == title ? n : Node(n.Children, title)).FirstOrDefault(n => n is not null);

    [Fact]
    public async Task Ctrl_click_joins_and_leaves_the_selection_and_a_cell_item_stands_alone()
    {
        DesignViewModel design = await OpenAsync();
        design.Select(Item(design, "C"));
        design.Select(Item(design, "D"), ItemSelection.Toggle);
        Assert.Equal(["C", "D"], Names(design));
        Assert.Equal("D", design.SelectedItem!.Name);                                    // the one clicked last: the panels show it
        Assert.True(Node(design.Outline, "C")!.IsInSelection);
        Assert.True(Node(design.Outline, "D")!.IsSelected);

        design.Select(Item(design, "C"), ItemSelection.Toggle);
        Assert.Equal(["D"], Names(design));
        Assert.False(Node(design.Outline, "C")!.IsInSelection);

        design.Select(Item(design, "D1"), ItemSelection.Toggle);                         // a cell's item: alone
        Assert.Equal(["D1"], Names(design));
        design.Select(Item(design, "C"), ItemSelection.Toggle);                          // a selection holding one: replaced
        Assert.Equal(["C"], Names(design));

        design.Select(Item(design, "Panel"));
        design.Select(Item(design, "A"), ItemSelection.Toggle);                          // inside Panel: Panel leaves
        Assert.Equal(["A"], Names(design));
        design.Select(Item(design, "B"), ItemSelection.Toggle);
        design.Select(Item(design, "Panel"), ItemSelection.Toggle);                      // holds A and B: they leave
        Assert.Equal(["Panel"], Names(design));

        design.SelectedItem = Item(design, "E");                                         // set directly: alone
        Assert.Equal(["E"], Names(design));
    }

    [Fact]
    public async Task Shift_click_in_the_outline_takes_the_siblings_between()
    {
        DesignViewModel design = await OpenAsync();
        design.Select(Item(design, "C"));
        design.Select(Item(design, "Rule"), ItemSelection.Range);
        Assert.Equal(["C", "D", "E", "Rule"], Names(design));

        design.Select(Item(design, "A"), ItemSelection.Range);                           // not a sibling of Rule: joins alone
        Assert.Equal(["C", "D", "E", "Rule", "A"], Names(design));
    }

    [Fact]
    public async Task The_rubber_band_takes_the_items_wholly_inside_it_outermost_first()
    {
        DesignViewModel design = await OpenAsync();
        Assert.Equal(1, design.SelectArea(new LayoutRect(-0.1, 1.9, 3.5, 1.2)));        // Panel, A and B inside: Panel
        Assert.Equal(["Panel"], Names(design));

        Assert.Equal(2, design.SelectArea(new LayoutRect(2.6, 2.6, -2.4, -0.4)));        // drawn up and left: A and B
        Assert.Equal(["A", "B"], Names(design));

        Assert.Equal(3, design.SelectArea(new LayoutRect(-0.1, 3.4, 6.5, 0.7), add: true));
        Assert.Equal(["A", "B", "C", "D", "Rule"], Names(design));

        Assert.Equal(0, design.SelectArea(new LayoutRect(0.1, 1.1, 0.2, 0.2)));          // in the table: cells never are
        Assert.Empty(design.SelectedItems);
        Assert.Null(design.SelectedItem);
    }

    [Fact]
    public async Task Several_items_move_as_one_undo_step_a_line_keeping_its_size()
    {
        DesignViewModel design = await OpenAsync();
        design.Select(Item(design, "C"));
        design.Select(Item(design, "Rule"), ItemSelection.Toggle);
        Assert.Null(design.Place(design.SelectedItems, 0.5, 0.25, 0.25, 0));

        Assert.Equal(("0.5in", "2.75in", "1.25in"), (Text(design, "C", "Left"), Text(design, "C", "Top"), Text(design, "C", "Width")));
        Assert.Equal(("4.5in", "3.25in", "2in"), (Text(design, "Rule", "Left"), Text(design, "Rule", "Top"), Text(design, "Rule", "Width")));
        Assert.Equal("Size of 2 items", design.History.UndoTitle);
        Assert.Equal(["C", "Rule"], Names(design));                                      // still selected after the edit

        design.Undo();
        Assert.Equal(("0in", "2.5in"), (Text(design, "C", "Left"), Text(design, "C", "Top")));
        Assert.Equal("4in", Text(design, "Rule", "Left"));

        design.Select(Item(design, "C"));
        design.Select(Item(design, "D1"), ItemSelection.Toggle);
        Assert.StartsWith("D1 fills its tablix cell", design.Place([Item(design, "C"), Item(design, "D1")], 0.5, 0));
    }

    [Fact]
    public async Task Several_items_are_removed_as_one_undo_step_and_the_outline_follows()
    {
        DesignViewModel design = await OpenAsync();
        design.Select(Item(design, "C"));
        design.Select(Item(design, "D"), ItemSelection.Toggle);
        Assert.Equal("C is read by Textbox E (ReportItems!C): change that expression first.", design.RemoveSelected());

        design.Select(Item(design, "E"), ItemSelection.Toggle);                         // E goes too: nothing outside reads C
        Assert.Null(design.RemoveSelected());
        Assert.Null(design.Document!.FindItem("C"));
        Assert.Equal("Removed 3 items: C, D, E.", design.Status);
        Assert.Null(Node(design.Outline, "D"));

        design.SelectArea(new LayoutRect(0, 2.1, 3, 0.6));                               // A and B: Panel left with none
        Assert.Null(design.RemoveSelected());
        Assert.DoesNotContain("<ReportItems", Item(design, "Panel").Element.InnerXml, StringComparison.Ordinal);
        Assert.Empty(Node(design.Outline, "Panel")!.Children);

        design.Undo();
        design.Undo();
        Assert.NotNull(design.Document.FindItem("C"));
        Assert.Equal(["A", "B"], Node(design.Outline, "Panel")!.Children.Select(n => n.Title));
        Assert.NotNull(Node(design.Outline, "E"));
        Assert.Empty(design.SelectedItems);
    }

    [Fact]
    public async Task The_properties_of_several_items_are_those_they_share_and_an_edit_sets_them_all()
    {
        DesignViewModel design = await OpenAsync();
        design.Select(Item(design, "C"));
        design.Select(Item(design, "D"), ItemSelection.Toggle);

        Assert.Equal("2 items: C, D", Row(design, "Name").Value);
        Assert.Equal("2.5in", Row(design, "Top").Value);
        Assert.Equal(DesignViewModel.Mixed, Row(design, "Left").Value);
        Assert.Equal(DesignViewModel.Mixed, Row(design, "FontWeight").Value);
        Assert.Empty(design.SelectedExpressions);

        Assert.Null(design.EditProperty(Row(design, "FontWeight"), "Bold"));
        Assert.Equal("FontWeight of 2 items", design.History.UndoTitle);
        Assert.Equal("Bold", Row(design, "FontWeight").Value);
        Assert.Equal(["Bold", "Bold"], new[] { "C", "D" }.Select(n => Item(design, n).TextRuns[0].Style.Raw("FontWeight")));

        Assert.Equal("Top: \"x\" is not a size (1.5in, 2cm, 10mm, 12pt).", design.EditProperty(Row(design, "Top"), "x"));
        Assert.Null(design.EditProperty(Row(design, "Top"), "3in"));
        Assert.Equal(["3in", "3in"], new[] { "C", "D" }.Select(n => Text(design, n, "Top")));

        design.Select(Item(design, "Rule"), ItemSelection.Toggle);                       // a line: no text rows
        Assert.DoesNotContain(design.Properties, p => p.Name == "FontWeight");
        Assert.Equal("Line, Textbox", Row(design, "Kind").Value.Split(", ").Order().Aggregate((a, b) => a + ", " + b));
    }

    [Fact]
    public async Task Textboxes_of_several_text_runs_share_the_font_of_all_their_runs()
    {
        DesignViewModel design = await OpenAsync();
        System.Xml.XmlElement run = Item(design, "C").TextRuns[0].Element;
        run.ParentNode!.AppendChild(run.CloneNode(deep: true));                         // C: two runs in one paragraph
        design.Select(Item(design, "C"));
        design.Select(Item(design, "D"), ItemSelection.Toggle);

        Assert.Equal(DesignViewModel.Mixed, Row(design, "FontWeight").Value);
        Assert.Null(design.EditProperty(Row(design, "FontWeight"), "Bold"));
        Assert.Equal(["Bold", "Bold", "Bold"], new[] { "C", "D" }.SelectMany(n => Item(design, n).TextRuns).Select(r => r.Style.Raw("FontWeight")));
        Assert.Null(design.EditProperty(Row(design, "TextAlign"), "Right"));
        Assert.Equal("TextAlign of 2 items", design.History.UndoTitle);
    }
}
