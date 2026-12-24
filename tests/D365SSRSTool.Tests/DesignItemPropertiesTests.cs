using System.Xml;
using D365KnowledgeBase.Reports;
using D365SSRSTool.Core.Catalog;
using D365SSRSTool.Core.Design;
using D365SSRSTool.Core.ViewModels;

namespace D365SSRSTool.Tests;

/// <summary>What an item does on the page (grows, stays whole, breaks the page, hidden, toggled), its name, and the lists of the style rows.</summary>
public sealed class DesignItemPropertiesTests : IDisposable
{
    private readonly FakePackagesFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    private static readonly string Items =
        TestRdl.LinesTable() +
        TestRdl.Textbox("Title", "Title", "1in", "0in", "2in", "0.3in", runStyle: "<Color>#1F4E79</Color><FontFamily>Segoe UI</FontFamily>") +
        TestRdl.Textbox("Reader", "=ReportItems!Title.Value & \"Title\"", "1.5in", "0in", "2in", "0.3in") +
        TestRdl.Textbox("Total", "=Sum(Fields!Amount.Value, \"Lines2\")", "2in", "0in", "2in", "0.3in") +
        "<Rectangle Name=\"Box\"><ReportItems>" + TestRdl.Textbox("Inside", "Inside", "0in", "0in", "1in", "0.2in") + "</ReportItems>" +
        TestRdl.Position("2.5in", "0in", "2in", "0.5in") + "</Rectangle>";

    private async Task<DesignViewModel> OpenAsync(string? items = null)
    {
        string rdl = TestRdl.Report2016(TestRdl.DataSet("Data", "Id", "Name", "Amount", "Notes"), (items ?? Items).Replace("<DataSetName>Lines<", "<DataSetName>Data<"));
        string path = _folder.WriteReport("Pkg", "Model", "Invoice", TestRdl.AxReport("Invoice", ("Report", rdl)));
        var design = new DesignViewModel { PackagesFolder = _folder.Root, InstalledFonts = ["Arial", "Segoe UI", "Verdana"] };
        await design.OpenAsync(new ReportEntry("Invoice", "Model", "Pkg", path));
        return design;
    }

    private static PropertyRow Row(DesignViewModel design, string name) => design.Properties.First(p => p.Name.Trim() == name);

    private static string? Edit(DesignViewModel design, string name, string text) => design.EditProperty(Row(design, name), text);

    private static void Select(DesignViewModel design, params string[] names)
    {
        design.SelectedItem = design.Document!.FindItem(names[0]);
        foreach (string name in names.Skip(1)) design.Select(design.Document.FindItem(name)!, ItemSelection.Toggle);
    }

    private static string[] Elements(DesignViewModel design, string item) =>
        [.. design.Document!.FindItem(item)!.Element.ChildNodes.OfType<XmlElement>().Select(e => e.LocalName)];

    [Fact]
    public async Task Switches_are_written_where_Visual_Studio_writes_them_and_false_takes_them_away()
    {
        DesignViewModel design = await OpenAsync();
        string read = design.Document!.ToText();
        Select(design, "Title");
        Assert.Equal(("false", "false", "false"), (Row(design, "CanGrow").Value, Row(design, "CanShrink").Value, Row(design, "KeepTogether").Value));

        Assert.Null(Edit(design, "KeepTogether", "true"));
        Assert.Null(Edit(design, "CanGrow", "TRUE"));
        Assert.Null(Edit(design, "CanShrink", "true"));

        Assert.Equal(["CanGrow", "CanShrink", "KeepTogether", "Paragraphs"], Elements(design, "Title").Take(4));
        Assert.Equal("true", design.Document.FindItem("Title")!.Property("CanGrow"));
        Assert.Contains("true or false", Edit(design, "CanGrow", "maybe"));

        Assert.Null(Edit(design, "CanGrow", "false"));
        Assert.Null(Edit(design, "CanShrink", ""));
        Assert.Equal(["KeepTogether", "Paragraphs"], Elements(design, "Title").Take(2));

        while (design.History.CanUndo) design.Undo();
        Assert.Equal(read, design.Document.ToText());
    }

    [Fact]
    public async Task A_page_break_goes_with_all_it_holds()
    {
        DesignViewModel design = await OpenAsync();
        Select(design, "Lines", "Box");
        Assert.Equal("None", Row(design, "PageBreak").Value);

        Assert.Null(Edit(design, "PageBreak", "startandend"));
        Assert.Equal(["ReportItems", "PageBreak"], Elements(design, "Box").Take(2));
        string[] table = Elements(design, "Lines");
        Assert.Equal(Array.IndexOf(table, "DataSetName") + 1, Array.IndexOf(table, "PageBreak"));
        Assert.Equal("StartAndEnd", Row(design, "PageBreak").Value);

        Assert.Null(Edit(design, "PageBreak", "None"));
        Assert.DoesNotContain("PageBreak", Elements(design, "Box").Concat(Elements(design, "Lines")));
        Assert.Contains("None or Start or End or StartAndEnd", Edit(design, "PageBreak", "Between"));       // a group's only
    }

    [Fact]
    public async Task Repeating_column_headers_of_a_table_says_what_repeats_its_header_row()
    {
        DesignViewModel design = await OpenAsync();
        Select(design, "Lines");

        Assert.Null(Edit(design, "RepeatColumnHeaders", "true"));

        Assert.Equal("true", design.Document!.FindItem("Lines")!.Property("RepeatColumnHeaders"));
        Assert.Contains("RepeatOnNewPage (select the row)", design.Status);
    }

    [Fact]
    public async Task Repeated_values_are_hidden_within_the_groups_around_the_cell_or_its_dataset()
    {
        DesignViewModel design = await OpenAsync();
        Select(design, "D1");
        Assert.Equal(["Data", "Details"], Row(design, "HideDuplicates").Choices);
        Assert.Null(Edit(design, "HideDuplicates", "data"));
        Assert.Equal("Data", design.Document!.FindItem("D1")!.Property("HideDuplicates"));

        Select(design, "H1");
        Assert.Equal(["Data"], Row(design, "HideDuplicates").Choices);
        Select(design, "Title");
        Assert.DoesNotContain(design.Properties, p => p.Name == "HideDuplicates");
    }

    [Fact]
    public async Task An_item_is_hidden_and_toggled_by_a_textbox_that_can()
    {
        DesignViewModel design = await OpenAsync();
        Select(design, "Box");
        Assert.Equal(["H1", "H2", "H3", "Reader", "Title", "Total"], Row(design, "ToggleItem").Suggestions);   // not its own textbox, nor the cells of the table's groups

        Assert.Null(Edit(design, "Hidden", "true"));
        Assert.Null(Edit(design, "ToggleItem", "Title"));
        XmlElement visibility = design.Document!.FindItem("Box")!.Element.ChildNodes.OfType<XmlElement>().Single(e => e.LocalName == "Visibility");
        Assert.Equal("<Hidden>true</Hidden><ToggleItem>Title</ToggleItem>", visibility.InnerXml.Replace($" xmlns=\"{RdlNamespaces.Rdl2016}\"", ""));

        Assert.Contains("no textbox", Edit(design, "ToggleItem", "Lines"));
        Assert.Contains("cannot show or hide Box", Edit(design, "ToggleItem", "D1"));
        Assert.Contains("cannot show or hide Box", Edit(design, "ToggleItem", "Inside"));

        Select(design, "Reader");
        Assert.Null(design.RemoveSelected());
        Select(design, "Title");
        Assert.Contains("Title is the ToggleItem of Rectangle Box", design.RemoveSelected());

        Select(design, "Box");
        Assert.Null(Edit(design, "PageBreak", "Start"));
        Assert.Contains("SSRS ignores the page break", design.Status);
        Assert.Null(Edit(design, "ToggleItem", ""));
        Assert.Null(Edit(design, "Hidden", ""));
        Assert.DoesNotContain("Visibility", Elements(design, "Box"));

        Select(design, "D1");
        Assert.Equal(["D2", "D3", "H1", "H2", "H3", "Inside", "N1", "N3", "Title", "Total"], Row(design, "ToggleItem").Suggestions);
        Select(design, "H1");                                                                       // a header is not in the details
        Assert.Equal(["H2", "H3", "Inside", "Title", "Total"], Row(design, "ToggleItem").Suggestions);
    }

    [Fact]
    public async Task A_renamed_item_takes_what_names_it_along()
    {
        DesignViewModel design = await OpenAsync();
        string read = design.Document!.ToText();
        Select(design, "Box");
        Edit(design, "ToggleItem", "Title");
        Select(design, "Title");

        Assert.Null(Edit(design, "Name", "Heading"));

        Assert.Equal("Heading", design.SelectedItem!.Name);
        Assert.Equal("Heading", Row(design, "Name").Value);
        Assert.Equal("=ReportItems!Heading.Value & \"Title\"", design.Document.FindItem("Reader")!.TextRuns[0].Value);       // a text is no name
        Assert.Contains("<ToggleItem>Heading</ToggleItem>", design.Document.ToText());
        Assert.Equal("Renamed Title to Heading: 2 references to it changed too.", design.Status);
        Assert.Contains(design.Outline.SelectMany(Flatten), n => n.Title == "Heading");

        Assert.Contains("already the name", Edit(design, "Name", "lines"));
        Assert.Contains("already the name", Edit(design, "Name", "Details"));
        Assert.Contains("is not a name", Edit(design, "Name", "2nd title"));
        Assert.NotNull(Edit(design, "Name", ""));
        Assert.Null(Edit(design, "Name", "HEADING"));                                               // its own name, spelled otherwise

        while (design.History.CanUndo) design.Undo();
        Assert.Equal(read, design.Document.ToText());
    }

    [Fact]
    public async Task A_renamed_table_is_followed_by_the_totals_over_it()
    {
        DesignViewModel design = await OpenAsync(Items.Replace("Lines2", "Lines"));
        Select(design, "Lines");
        Assert.Null(Edit(design, "Name", "InvoiceLines"));
        Assert.Equal("=Sum(Fields!Amount.Value, \"InvoiceLines\")", design.Document!.FindItem("Total")!.TextRuns[0].Value);
    }

    [Fact]
    public async Task Style_rows_have_lists_with_what_the_design_uses_first()
    {
        DesignViewModel design = await OpenAsync();
        Select(design, "Title");

        Assert.Equal(["#1F4E79", "Transparent", "AliceBlue"], Row(design, "Color").Suggestions!.Take(3));
        Assert.True(Row(design, "Color").IsColor);
        Assert.Equal(["Segoe UI", "Arial", "Verdana"], Row(design, "FontFamily").Suggestions);
        Assert.Contains("N2", Row(design, "Format").Suggestions!);
        Assert.Equal(["General", "Left", "Center", "Right"], Row(design, "TextAlign").Choices);

        Assert.Null(Edit(design, "TextAlign", "center"));
        Assert.Equal("Center", Row(design, "TextAlign").Value);
        Assert.Contains("General or Left", Edit(design, "TextAlign", "Middle"));
        Assert.Null(Edit(design, "TextAlign", "=IIf(True, \"Left\", \"Right\")"));
        Assert.Contains("is not a color", Edit(design, "Color", "Bleu"));
        Assert.Null(Edit(design, "Color", "#80FF0000"));
        Assert.Null(Edit(design, "BackgroundColor", "LightGrey"));
        Assert.Null(Edit(design, "Format", "0.000"));                                                // any format

        Select(design, "Title", "Reader");
        Assert.Equal(["Normal", "Italic"], Row(design, "FontStyle").Choices);
        Assert.Null(Edit(design, "FontStyle", "Italic"));
        Assert.All(new[] { "Title", "Reader" }, n => Assert.Equal("Italic", design.Document!.FindItem(n)!.TextRuns[0].Style.FontStyle));
    }

    [Fact]
    public async Task The_reference_opens_on_the_values_of_the_property_edited()
    {
        DesignViewModel design = await OpenAsync();
        Select(design, "Title");
        await design.Reference.LoadAsync();
        design.SelectedSlot = design.ExpressionSlots.First(s => s.Name == "TextAlign");

        Assert.Equal("Values (TextAlign)", design.Reference.SelectedCategory!.Name);
        Assert.Equal(["General", "Left", "Center", "Right"], design.Reference.Items.Select(i => i.Name));
        Assert.Equal(("Center", 6), design.Reference.Items[2].InsertInto("Left", 4, 0));
        Assert.Equal(("=IIf(True, \"Center\")", 19), design.Reference.Items[2].InsertInto("=IIf(True, )", 11, 0));

        design.SelectedSlot = design.ExpressionSlots.First(s => s.Name == "TopBorder Style");
        Assert.Contains("DashDotDot", design.Reference.Items.Select(i => i.Name));
        design.SelectedSlot = design.ExpressionSlots.First(s => s.Name == "MarkupType");
        Assert.Equal(["None", "HTML"], design.Reference.Items.Select(i => i.Name));
        design.SelectedSlot = design.ExpressionSlots.First(s => s.Name == "Color");
        Assert.Equal("#1F4E79", design.Reference.Items[0].Color);

        design.SelectedSlot = design.ExpressionSlots.First(s => s.Name == "ToolTip" && s.Group == "Other");
        Assert.DoesNotContain(design.Reference.Categories, c => c.IsValues);
        Assert.Equal("Text", design.Reference.SelectedCategory!.Name);
    }

    private static IEnumerable<OutlineNode> Flatten(OutlineNode node) => node.Children.SelectMany(Flatten).Prepend(node);
}
