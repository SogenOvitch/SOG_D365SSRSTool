using D365KnowledgeBase.Reports;
using D365SSRSTool.Contracts;
using D365SSRSTool.Core.Catalog;
using D365SSRSTool.Core.Design;
using D365SSRSTool.Core.ViewModels;

namespace D365SSRSTool.Tests;

/// <summary>
/// The page setup and the bands: selected instead of items, their properties set, a band sized (not past its items),
/// the page header and footer added and removed, and whether the body fits across the page.
/// </summary>
public sealed class DesignPartsTests : IDisposable
{
    private readonly FakePackagesFolder _folder = new();

    // Page header (1in) with Logo; body 6.5in x 4in with Note (3.25in down, 0.25in high) and Rule (4in to 6in across).
    private static readonly string Rdl = TestRdl.Report2016(string.Empty,
        TestRdl.Textbox("Note", "n", "3.25in", "0in", "1in", "0.25in") +
        "<Line Name=\"Rule\"><Top>1in</Top><Left>4in</Left><Height>0in</Height><Width>2in</Width><Style /></Line>",
        TestRdl.Textbox("Logo", "x", "0in", "0in", "1in", "0.25in"));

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

    private static PropertyRow Row(DesignViewModel design, string name) => design.Properties.First(p => p.Name.Trim() == name);

    // "//Body/Height": the first such element, namespaces aside.
    private static string? Text(DesignViewModel design, string path) =>
        design.Document!.Xml.SelectSingleNode("//" + string.Join("/", path.TrimStart('/').Split('/').Select(n => $"*[local-name()='{n}']")))?.InnerText;

    private static string? Page(DesignViewModel design, string path) => Text(design, "//Page/" + path);

    [Fact]
    public async Task The_section_selected_in_the_outline_is_the_one_shown_and_edited()
    {
        // A second section: 5in wide, its items Note2, Rule2, Logo2, a page of 11in x 8.5in.
        int from = Rdl.IndexOf("<ReportSection>", StringComparison.Ordinal), to = Rdl.IndexOf("</ReportSections>", StringComparison.Ordinal);
        string second = Rdl[from..to].Replace("\"Note\"", "\"Note2\"").Replace("\"Rule\"", "\"Rule2\"").Replace("\"Logo\"", "\"Logo2\"")
                                     .Replace("<Width>6.5in</Width>", "<Width>6.25in</Width>").Replace("</PageHeader>", "</PageHeader><PageHeight>8.5in</PageHeight><PageWidth>11in</PageWidth>");
        DesignViewModel design = await OpenAsync(Rdl.Insert(to, second));
        Assert.Equal(["Section 1", "Section 2"], design.Outline.Select(n => n.Title));
        Assert.Equal([(DesignPart.Page, 1), (DesignPart.PageHeader, 1), (DesignPart.Body, 1)], design.Outline[1].Children.Select(n => (n.Part!.Value, n.Section)));
        List<string> Shown() => [.. design.Layout!.Boxes.Select(b => b.Item.Name)];
        Assert.Contains("Note", Shown());
        List<string?> Widths(string path) => [.. design.Document!.Sections.Select(s => path == "Page" ? s.PageWidth : s.Width)];

        // Its page setup, then its body and its own header, one undo step each.
        design.SelectedPart = DesignPart.Page;
        design.SelectPart(DesignPart.Page, 1);
        Assert.Equal((1, true, "11in"), (design.SectionIndex, design.Outline[1].Children[0].IsSelected, Row(design, "PageWidth").Value));
        Assert.Equal(["Logo2", "Note2", "Rule2"], Shown());
        Assert.Null(design.EditProperty(Row(design, "PageWidth"), "10in"));
        Assert.Equal([null, "10in"], Widths("Page"));
        Assert.Null(design.SizePart(DesignPart.Body, -0.25, 0));
        Assert.Equal(["6.5in", "6in"], Widths("Body"));
        Assert.Null(design.AddItem("Textbox"));
        Assert.Contains(design.SelectedItem!.Name, design.Document!.Sections[1].Items.Select(i => i.Name));
        Assert.Null(design.RemoveBand(DesignPart.PageHeader));
        Assert.Equal([true, false], design.Document.Sections.Select(s => s.PageHeader is not null));
        for (int i = 0; i < 4; i++) design.Undo();
        Assert.False(design.HasUnsavedChanges);

        // An item selected shows its section; items of the other one leave the selection.
        design.SelectedItem = design.Document.FindItem("Note");
        Assert.Equal(0, design.SectionIndex);
        design.Select(design.Document.FindItem("Rule2")!, ItemSelection.Toggle);
        Assert.Equal((1, "Rule2"), (design.SectionIndex, string.Join(",", design.SelectedItems.Select(i => i.Name))));
        design.ShowSection(0);
        Assert.Equal((0, "", "Section 1 of 2 of Report."), (design.SectionIndex, string.Join(",", design.SelectedItems.Select(i => i.Name)), design.Status));
    }

    [Fact]
    public async Task A_part_is_selected_instead_of_items_and_shows_its_properties()
    {
        DesignViewModel design = await OpenAsync();
        Assert.Equal(["Page", "Page header", "Body"], design.Outline.Select(n => n.Title));
        Assert.Equal(DesignPart.Page, design.Outline[0].Part);

        design.SelectedItem = design.Document!.FindItem("Note");
        design.SelectedPart = DesignPart.Body;
        Assert.Empty(design.SelectedItems);
        Assert.True(design.Outline[2].IsSelected);
        Assert.Equal("4in", Row(design, "Height").Value);
        Assert.Equal("6.5in", Row(design, "Width").Value);
        Assert.Equal("Body 6.5in + margins 0in = 6.5in of a page 8.5in wide: fits.", Row(design, "Width used").Value);

        design.Select(design.Document.FindItem("Note")!);
        Assert.Null(design.SelectedPart);

        Assert.Equal(DesignPart.PageHeader, design.PartAt(-0.1, 0.5));
        Assert.Equal(DesignPart.Body, design.PartAt(3, 2));
        Assert.Equal(DesignPart.Page, design.PartAt(7, 2));
        Assert.Equal(DesignPart.Page, design.PartAt(1, 5.5));
        Assert.Null(design.PartAt(8.6, 2));                      // past the page width (8.5in, no margins): nothing
        Assert.Null(design.PartAt(-0.1, 5.5));                   // the gutter beside no band

        design.SelectedPart = DesignPart.Page;
        Assert.True(design.ClearSelection());
        Assert.Null(design.SelectedPart);
        design.SelectedItem = design.Document.FindItem("Note");
        Assert.True(design.ClearSelection());
        Assert.Empty(design.SelectedItems);
        Assert.Empty(design.Properties);
        Assert.DoesNotContain(design.Outline, n => n.IsSelected);
        Assert.False(design.ClearSelection());
    }

    [Fact]
    public async Task The_page_setup_is_set_and_tells_when_the_body_no_longer_fits()
    {
        DesignViewModel design = await OpenAsync();
        design.SelectedPart = DesignPart.Page;
        Assert.Equal("", Row(design, "LeftMargin").Value);

        Assert.Null(design.EditProperty(Row(design, "LeftMargin"), "1in"));
        Assert.Null(design.EditProperty(Row(design, "RightMargin"), "1.5in"));
        Assert.Equal("1.5in", Page(design, "RightMargin"));
        Assert.Equal("Body 6.5in + margins 2.5in = 9in of a page 8.5in wide: 0.5in too wide.", Row(design, "Width used").Value);
        Assert.EndsWith("0.5in too wide. A page then spills across.", design.Status);
        Assert.Equal("RightMargin of Page", design.History.UndoTitle);

        Assert.NotNull(design.EditProperty(Row(design, "Columns"), "0"));
        Assert.Null(design.EditProperty(Row(design, "Columns"), "2"));
        Assert.Equal("Body 6.5in x 2 columns + spacing 0.5in + margins 2.5in = 16in of a page 8.5in wide: 7.5in too wide.", Row(design, "Width used").Value);

        design.SelectedPart = DesignPart.PageHeader;
        Assert.Null(design.EditProperty(Row(design, "PrintOnFirstPage"), "TRUE"));
        Assert.Equal("true", Text(design, "//PageHeader/PrintOnFirstPage"));
        Assert.Equal("PrintOnLastPage: true or false.", design.EditProperty(Row(design, "PrintOnLastPage"), "yes"));
        Assert.Equal("Height: \"\" is not a size (1.5in, 2cm, 10mm, 12pt).", design.EditProperty(Row(design, "Height"), ""));
    }

    [Fact]
    public async Task A_size_typed_for_a_band_holds_its_items()
    {
        DesignViewModel design = await OpenAsync();
        design.SelectedPart = DesignPart.PageHeader;
        Assert.Equal("Height: Logo reaches 0.25in down. Give at least that, or move it first.", design.EditProperty(Row(design, "Height"), "0.2in"));
        Assert.Equal("Height: Logo reaches 0.635cm down. Give at least that, or move it first.", design.EditProperty(Row(design, "Height"), "0.5cm"));
        Assert.False(design.HasUnsavedChanges);
        Assert.Null(design.EditProperty(Row(design, "Height"), "0.25in"));

        design.SelectedPart = DesignPart.Body;
        Assert.StartsWith("Height: Note reaches 3.5in down.", design.EditProperty(Row(design, "Height"), "3in"));
        Assert.StartsWith("Width: Rule reaches 6in across.", design.EditProperty(Row(design, "Width"), "5.9in"));
        Assert.Null(design.EditProperty(Row(design, "Width"), "6in"));
    }

    [Fact]
    public async Task A_band_too_small_when_opened_may_grow_a_little()
    {
        DesignViewModel design = await OpenAsync(Rdl.Replace("<Height>4in</Height>", "<Height>2in</Height>"));
        design.SelectedPart = DesignPart.Body;
        Assert.NotNull(design.EditProperty(Row(design, "Height"), "1.9in"));
        Assert.Null(design.EditProperty(Row(design, "Height"), "2.5in"));
        Assert.Equal("2.5in", Text(design, "//Body/Height"));
    }

    [Fact]
    public async Task A_band_is_sized_but_not_past_its_items()
    {
        DesignViewModel design = await OpenAsync();
        Assert.Null(design.SizePart(DesignPart.Body, -3, -3));
        Assert.Equal("3.5in", Text(design, "//Body/Height"));            // Note's bottom
        Assert.Equal("6in", Text(design, "//ReportSection/Width"));      // Rule's right end
        Assert.Equal("Size of Body", design.History.UndoTitle);
        Assert.Equal(DesignPart.Body, design.SelectedPart);

        Assert.Null(design.SizePart(DesignPart.PageHeader, 0, 0.51));
        Assert.Equal("1.5in", Text(design, "//PageHeader/Height"));      // snapped to 1/32in
        Assert.Equal(1.5, design.Layout!.Bands[0].Rect.Height);

        design.Undo();
        design.Undo();
        Assert.Equal("4in", Text(design, "//Body/Height"));
        Assert.NotNull(design.SizePart(DesignPart.Page, 0, 1));
    }

    [Fact]
    public async Task A_2008_design_has_its_page_setup_and_bands_too()
    {
        string rdl = Rdl.Replace(RdlNamespaces.Rdl2016, RdlNamespaces.Rdl2008).Replace("<ReportSections><ReportSection>", "").Replace("</ReportSection></ReportSections>", "")
            .Replace("</PageHeader>", "</PageHeader><PageWidth>8in</PageWidth><LeftMargin>1in</LeftMargin><Columns>1</Columns>");
        DesignViewModel design = await OpenAsync(rdl);
        Assert.Equal(["Page", "Page header", "Body"], design.Outline.Select(n => n.Title));
        Assert.NotNull(design.Layout!.Find(design.Document!.FindItem("Logo")!));
        Assert.Equal((8, 1, 6.5), (design.Layout.Fit.PageWidth, design.Layout.Fit.LeftMargin, design.Layout.Fit.BodyWidth));
        design.SelectPart(DesignPart.Page, 0);
        Assert.Equal(("8in", "1"), (Row(design, "PageWidth").Value, Row(design, "Columns").Value));

        // Where the schema takes them: in Page, before its sizes.
        Assert.Null(design.AddBand(DesignPart.PageFooter));
        Assert.Equal(["PageHeader", "PageFooter", "PageWidth", "LeftMargin", "Columns"],
                     design.Document.Root["Page", RdlNamespaces.Rdl2008]!.ChildNodes.OfType<System.Xml.XmlElement>().Select(e => e.LocalName));
        Assert.Null(design.RemoveBand(DesignPart.PageHeader));
        Assert.Null(design.AddBand(DesignPart.PageHeader));
        Assert.Equal("PageHeader", design.Document.Root["Page", RdlNamespaces.Rdl2008]!.ChildNodes.OfType<System.Xml.XmlElement>().First().LocalName);
    }

    [Fact]
    public async Task An_item_added_goes_into_the_band_selected_which_grows_to_hold_it()
    {
        DesignViewModel design = await OpenAsync();
        design.SelectPart(DesignPart.PageHeader, 0);
        Assert.StartsWith("SSRS takes no data region or subreport in the page header", design.AddItem("Chart"), StringComparison.Ordinal);
        Assert.Null(design.AddItem("Textbox"));
        Assert.Equal(("Textbox1", RdlArea.PageHeader, "0in"), (design.SelectedItem!.Name, design.SelectedItem.Area, design.SelectedItem.Top));
        Assert.Equal("Added Textbox Textbox1 to Page header.", design.Status);
        Assert.Equal("1in", Page(design, "PageHeader/Height"));

        // Below the one selected, past the bottom: header and item are one undo step.
        Assert.Null(design.AddItem("Rectangle"));
        Assert.Equal(("0.28125in", "1.28125in"), (design.SelectedItem!.Top, Page(design, "PageHeader/Height")));
        Assert.Equal("Added Rectangle Rectangle1 to Page header. Page header is now 1.28125in high to hold it.", design.Status);
        design.Undo();
        Assert.Equal((null, "1in"), (design.Document!.FindItem("Rectangle1"), Page(design, "PageHeader/Height")));
        design.Redo();
        Assert.Equal("1.28125in", Page(design, "PageHeader/Height"));

        design.AddBand(DesignPart.PageFooter);                                       // selected once added
        Assert.True(DesignImageTests.Ask(design, "External", "https://example.com/logo.png").Add());
        Assert.Equal(RdlArea.PageFooter, design.SelectedItem!.Area);
        foreach (DesignPart part in new[] { DesignPart.Page, DesignPart.Body })
        {
            design.SelectPart(part, 0);
            Assert.Null(design.AddItem("Line"));
            Assert.Equal(RdlArea.Body, design.SelectedItem!.Area);
        }
        Assert.Equal("4in", Text(design, "//Body/Height"));
    }

    [Fact]
    public async Task The_body_grows_down_and_across_in_the_unit_it_uses_and_never_below_the_item()
    {
        // 10.16cm x 16.51cm; the rectangle Box ends at 6.2in, and 3.6666in down.
        string rdl = Rdl.Replace("<Height>4in</Height></Body><Width>6.5in</Width>", "<Height>10.16cm</Height></Body><Width>16.51cm</Width>")
            .Replace("<Line Name=\"Rule\">", "<Rectangle Name=\"Box\"><Top>3.3333in</Top><Left>5in</Left><Height>0.3333in</Height><Width>1.2in</Width></Rectangle><Line Name=\"Rule\">");
        DesignViewModel design = await OpenAsync(rdl);
        design.SelectedItem = design.Document!.FindItem("Box");
        Assert.True(DesignImageTests.Ask(design, "External", "https://example.com/logo.png").Add());                                       // into the rectangle: 1in x 1in, past its bottom and the body's
        Assert.Equal("Added Image Image1 to Box: https://example.com/logo.png. Body is now 11.00659cm high to hold it.", design.Status);   // 4.3333in = 11.006582cm
        Assert.Equal("16.51cm", Text(design, "//ReportSection/Width"));

        design.SelectedItem = design.Document.FindItem("Rule");                       // 4in to 6in across: a rectangle of 2in fits
        Assert.Null(design.AddItem("Rectangle"));
        Assert.EndsWith("to Body.", design.Status, StringComparison.Ordinal);
        design.SelectedItem = design.Document.FindItem("Box");
        design.Place(design.SelectedItem!, 0.5, 0);
        Assert.Equal("Position of Box: \"5.5in\". The body is now 17.018cm wide to hold it.", design.Status);   // 6.7in
        string clip = design.CopySelection()!;
        design.ClearSelection();                                                      // else into Box
        Assert.Null(design.Paste(clip));
        Assert.Contains(" Body is now 11.32409cm high, and the body 17.3355cm wide, to hold it.", design.Status);   // 0.125in past Box and its image: 4.4583in, 6.825in
        Assert.True(design.Layout!.Find(design.SelectedItem!)!.Rect.Bottom <= design.Layout.Bands.Single(b => b.Area == RdlArea.Body).Rect.Bottom);
    }

    [Fact]
    public async Task A_band_grows_with_the_items_moved_sized_or_typed_past_it()
    {
        DesignViewModel design = await OpenAsync();
        RdlReportItem Logo() => design.Document!.FindItem("Logo")!;
        List<string?> Sizes() => [Page(design, "PageHeader/Height"), Text(design, "//Body/Height"), Text(design, "//ReportSection/Width")];

        design.SelectedItem = Logo();
        Assert.Null(design.Place(Logo(), 0, 0.875));                                  // dragged: 0.25in high, in a header of 1in
        Assert.Equal("Position of Logo: \"0.875in\". Page header is now 1.125in high to hold it.", design.Status);
        Assert.Null(design.Place(Logo(), 0, 0, 0, 0.25));                             // sized
        Assert.Equal("Size of Logo: \"0.5in\". Page header is now 1.375in high to hold it.", design.Status);
        Assert.Null(design.EditProperty(Row(design, "Top"), "1in"));                  // typed
        Assert.Equal("Top of Logo: \"1in\". Page header is now 1.5in high to hold it.", design.Status);
        Assert.Null(design.Place(Logo(), 0, -1));                                     // back up: the header stays as it is
        Assert.Equal("Position of Logo: \"0in\".", design.Status);
        Assert.Equal(["1.5in", "4in", "6.5in"], Sizes());
        for (int i = 0; i < 4; i++) design.Undo();
        Assert.Equal((false, "1in"), (design.HasUnsavedChanges, Page(design, "PageHeader/Height")));

        // Items of two bands together: each band holds its own.
        design.SelectedItem = Logo();
        design.Select(design.Document!.FindItem("Note")!, ItemSelection.Toggle);
        Assert.Null(design.Place(design.SelectedItems, 6, 1));
        Assert.StartsWith("Position of 2 items: \"4.25in\". Page header is now 1.25in high, and Body 4.5in high, and the body 7in wide, to hold them.", design.Status, StringComparison.Ordinal);
        Assert.Equal(["1.25in", "4.5in", "7in"], Sizes());
        design.Undo();
        Assert.Equal(["1in", "4in", "6.5in"], Sizes());

        // Aligned with one further down.
        Assert.Null(design.Place(Logo(), 0, 0, 0, 0.5));
        design.SelectPart(DesignPart.PageHeader, 0);
        Assert.Null(design.AddItem("Rectangle"));                                     // 1in high, over Logo
        Assert.Null(design.Place(design.SelectedItem!, 2, 0.5));
        design.SelectedItem = Logo();
        design.Select(design.Document.FindItem("Rectangle1")!, ItemSelection.Toggle);
        Assert.Null(design.Arrange(Arrangement.SameHeight));
        Assert.Null(design.Arrange(Arrangement.AlignTops));
        Assert.Equal(("0.5in", "1in", "1.5in"), (Logo().Top, Logo().Height, Page(design, "PageHeader/Height")));
    }

    [Fact]
    public async Task The_body_grows_with_a_table_that_gets_wider_or_higher()
    {
        // A table of 4.5in x 0.65in in a body just as large.
        string rdl = TestRdl.Report2016(TestRdl.DataSet("Lines", "Id", "Name", "Amount", "Notes"), TestRdl.LinesTable());
        DesignViewModel design = await OpenAsync(rdl);
        LayoutRect table = design.Layout!.Find(design.Document!.FindItem("Lines")!)!.Rect;
        LayoutRect Body() => design.Layout!.Bands.Single(b => b.Area == RdlArea.Body).Rect;
        void Holds()
        {
            LayoutRect lines = design.Layout!.Find(design.Document!.FindItem("Lines")!)!.Rect;
            Assert.True(lines.Right <= Body().Right + 1e-6 && lines.Bottom <= Body().Bottom + 1e-6, design.Status);
        }
        design.SizePart(DesignPart.Body, table.Right - Body().Right, table.Bottom - Body().Bottom);
        double width = Body().Width;

        Assert.Null(design.SizeTablixBand(design.Document.FindItem("Lines")!, TablixAxis.Column, 1, 0.5));
        Assert.EndsWith("The body is now " + Text(design, "//ReportSection/Width") + " wide to hold it.", design.Status, StringComparison.Ordinal);
        Holds();
        design.SelectedItem = design.Document.FindItem("D1");
        Assert.Null(design.InsertTablixRow(below: true));
        Assert.EndsWith(" high to hold it.", design.Status, StringComparison.Ordinal);
        Holds();
        Assert.Null(design.InsertTablixColumn(right: true));
        Assert.EndsWith(" wide to hold it.", design.Status, StringComparison.Ordinal);
        Holds();
        for (int i = 0; i < 3; i++) design.Undo();
        Assert.Equal(width, Body().Width);
    }

    [Fact]
    public async Task A_paste_goes_into_the_band_selected_moved_up_to_fit()
    {
        DesignViewModel design = await OpenAsync();
        design.SelectedItem = design.Document!.FindItem("Note");                      // 3.25in down the body
        string clip = design.CopySelection()!;
        design.SelectPart(DesignPart.PageHeader, 0);
        Assert.Null(design.Paste(clip));
        Assert.Equal((RdlArea.PageHeader, "0.75in", "0in"), (design.SelectedItem!.Area, design.SelectedItem.Top, design.SelectedItem.Left));
        Assert.Equal("1in", Page(design, "PageHeader/Height"));

        design.ClearSelection();
        Assert.Null(design.Paste(clip));                                              // nothing selected: where it came from
        Assert.Equal((RdlArea.Body, "3.375in"), (design.SelectedItem!.Area, design.SelectedItem.Top));
        Assert.Equal("4in", Text(design, "//Body/Height"));
    }

    [Fact]
    public async Task A_page_footer_is_added_and_the_header_removed_with_its_items()
    {
        DesignViewModel design = await OpenAsync();
        Assert.Null(design.AddBand(DesignPart.PageFooter));
        Assert.Equal(["Page", "Page header", "Body", "Page footer"], design.Outline.Select(n => n.Title));
        Assert.Equal(DesignPart.PageFooter, design.SelectedPart);
        Assert.Equal("1in", Row(design, "Height").Value);
        Assert.Equal(["PageHeader", "PageFooter"], design.Document!.Sections[0].Page.ChildNodes.OfType<System.Xml.XmlElement>().Select(e => e.LocalName));
        Assert.Equal(6, design.Layout!.Height);
        Assert.Equal("The design has a page footer already.", design.AddBand(DesignPart.PageFooter));

        Assert.Null(design.RemoveBand(DesignPart.PageHeader));
        Assert.Equal("Removed the page header and its 1 item(s). Undo brings them back.", design.Status);
        Assert.Null(design.Document.FindItem("Logo"));
        Assert.Equal(["Page", "Body", "Page footer"], design.Outline.Select(n => n.Title));
        design.Undo();
        Assert.NotNull(design.Document.FindItem("Logo"));

        DesignViewModel reading = await OpenAsync(TestRdl.Report2016(string.Empty,
            TestRdl.Textbox("Copy", "=ReportItems!Logo.Value", "0in", "0in", "1in", "0.25in"),
            TestRdl.Textbox("Logo", "x", "0in", "0in", "1in", "0.25in")));
        Assert.StartsWith("Logo is read by", reading.RemoveBand(DesignPart.PageHeader));
        Assert.False(reading.History.CanUndo);
    }
}
