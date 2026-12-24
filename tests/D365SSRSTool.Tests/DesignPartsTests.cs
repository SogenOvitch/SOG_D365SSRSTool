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
