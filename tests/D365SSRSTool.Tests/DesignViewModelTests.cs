using D365SSRSTool.Core.Catalog;
using D365SSRSTool.Core.Design;
using D365SSRSTool.Core.ViewModels;

namespace D365SSRSTool.Tests;

/// <summary>The design pane: opening a report, the outline, report data usage, highlight, selection and display toggles.</summary>
public sealed class DesignViewModelTests : IDisposable
{
    private readonly FakePackagesFolder _folder = new();
    private int _labelScans;

    private static readonly string Rdl = TestRdl.Report2016(
        TestRdl.DataSet("Lines", "Id", "Amount", "Unused"),
        TestRdl.Tablix("Grid", "Lines", "=Fields!Amount.Value", "=Labels!@SYS7149 & Parameters!Company.Value") +
        TestRdl.Textbox("Title", "=Labels!@SYS7149", "3in", "0in", "2in", "0.3in"),
        headerItems: TestRdl.Textbox("PageNo", "=Globals!PageNumber", "0in", "5in", "1in", "0.25in"),
        parameters: TestRdl.Parameter("Company") + TestRdl.Parameter("Spare"));

    public void Dispose() => _folder.Dispose();

    private DesignViewModel NewDesign() => new(new LabelTextService((folder, language) =>
    {
        _labelScans++;
        return id => id == "@SYS7149" ? (language == "de" ? "Kunde" : "Customer") : null;
    }))
    { PackagesFolder = _folder.Root };

    private ReportEntry Report(string name, params (string Name, string? Text)[] designs)
    {
        string path = _folder.WriteReport("Pkg", "Model", name, TestRdl.AxReport(name, designs));
        return new ReportEntry(name, "Model", "Pkg", path);
    }

    private async Task<DesignViewModel> OpenAsync(string rdl = "")
    {
        DesignViewModel design = NewDesign();
        await design.OpenAsync(Report("Invoice", ("Auto", null), ("Report", rdl.Length == 0 ? Rdl : rdl)));
        return design;
    }

    [Fact]
    public async Task Opening_a_report_shows_its_first_precision_design()
    {
        DesignViewModel design = await OpenAsync();

        Assert.Equal("Report", Assert.Single(design.Designs).Name);
        Assert.Same(design.Designs[0], design.SelectedDesign);
        Assert.NotNull(design.Document);
        Assert.NotNull(design.Layout);
        Assert.Null(design.Message);
        Assert.Contains("RDL 2016", design.Status);
    }

    [Fact]
    public async Task A_report_with_only_auto_designs_says_so()
    {
        DesignViewModel design = NewDesign();

        await design.OpenAsync(Report("Auto", ("AutoDesign", null)));

        Assert.Null(design.Document);
        Assert.Contains("only auto designs", design.Message);
    }

    [Fact]
    public async Task A_design_that_is_not_xml_says_why()
    {
        DesignViewModel design = await OpenAsync("<Report><Body></Report>");

        Assert.Null(design.Layout);
        Assert.Contains("not well-formed", design.Message);
    }

    [Fact]
    public async Task Closing_the_report_clears_the_pane()
    {
        DesignViewModel design = await OpenAsync();

        await design.OpenAsync(null);

        Assert.Null(design.Document);
        Assert.Empty(design.Outline);
        Assert.Empty(design.Designs);
    }

    [Fact]
    public async Task The_outline_has_the_bands_and_the_items_in_them()
    {
        DesignViewModel design = await OpenAsync();

        Assert.Equal(new[] { "Page", "Page header", "Body" }, design.Outline.Select(n => n.Title));
        Assert.Equal(new[] { "PageNo" }, design.Outline[1].Children.Select(n => n.Title));
        Assert.Equal(new[] { "Grid", "Title" }, design.Outline[2].Children.Select(n => n.Title));
        Assert.Contains("B", design.Outline[2].Children[0].Children.Single(n => n.Title == "Lines").Children.Select(n => n.Title));     // in its row's group
    }

    [Fact]
    public async Task Report_data_counts_where_each_field_and_parameter_is_used()
    {
        DesignViewModel design = await OpenAsync();

        DataNode lines = design.Data[0];
        Assert.Equal(new[] { "Id (2)", "Amount (1)", "Unused (unused)" }, lines.Children.Select(n => n.Title));
        Assert.True(lines.Children[2].IsUnused);
        Assert.Equal(new[] { "Company (1)", "Spare (unused)" }, design.Data[1].Children.Select(n => n.Title));
    }

    [Fact]
    public async Task Selecting_a_field_highlights_the_items_that_use_it()
    {
        DesignViewModel design = await OpenAsync();

        design.SelectedData = design.Data[0].Children.Single(n => n.Name == "Id");

        // The group expression belongs to the tablix, the row header shows the value.
        Assert.Equal(new[] { "Grid", "GroupHead" }, design.Highlighted.Select(e => e.GetAttribute("Name")).Order());
        design.SelectedData = design.Data[0];
        Assert.Empty(design.Highlighted);
    }

    [Fact]
    public async Task Selecting_an_item_lists_its_properties_and_expressions_and_selects_it_in_the_outline()
    {
        DesignViewModel design = await OpenAsync();
        OutlineNode node = design.Outline[2].Children[0].Children.Single(n => n.Title == "Lines").Children.Single(n => n.Title == "B");

        design.SelectedItem = design.Document!.FindItem("B");

        Assert.True(node.IsSelected);
        Assert.True(node.Parent!.IsExpanded);
        Assert.Contains(design.Properties, p => p.Name == "Position" && p.Value == "fills its tablix cell");
        Assert.Contains(design.Properties, p => p.Name == "Dataset" && p.Value == "Lines (from Grid)");
        RdlUse(design, "Paragraphs/Paragraph/TextRuns/TextRun/Value");
        Assert.Equal(new[] { "Labels!@SYS7149", "Parameters!Company.Value" }, design.SelectedReferences);
        Assert.StartsWith("<Textbox Name=\"B\" xmlns=", design.SelectedXml);
    }

    private static void RdlUse(DesignViewModel design, string property) =>
        Assert.Equal(property, Assert.Single(design.SelectedExpressions).Property);

    [Fact]
    public async Task A_field_reference_shows_the_dataset_it_reads()
    {
        DesignViewModel design = await OpenAsync();

        design.SelectedItem = design.Document!.FindItem("A");

        Assert.Equal(new[] { "Fields!Amount.Value  (Lines)" }, design.SelectedReferences);
    }

    [Fact]
    public async Task Display_follows_both_toggles_and_the_label_language()
    {
        DesignViewModel design = await OpenAsync();

        Assert.Equal("«Expr»", design.DisplayText("=Labels!@SYS7149"));
        design.ShowExpressions = true;
        Assert.Equal("=Labels!@SYS7149", design.DisplayText("=Labels!@SYS7149"));

        design.ShowLabelText = true;
        await design.RefreshLabelsAsync();
        Assert.Equal("Customer", design.DisplayText("=Labels!@SYS7149"));
        Assert.Equal("=\"Customer\" & Parameters!Company.Value", design.DisplayText("=Labels!@SYS7149 & Parameters!Company.Value"));

        design.LabelLanguage = "de";
        await design.RefreshLabelsAsync();
        Assert.Equal("Kunde", design.DisplayText("=Labels!@SYS7149"));
        Assert.Equal("Total", design.DisplayText("Total"));
    }

    [Fact]
    public async Task Label_files_are_read_once_per_language()
    {
        DesignViewModel design = await OpenAsync();
        design.ShowLabelText = true;
        await design.RefreshLabelsAsync();

        design.ShowLabelText = false;
        design.ShowLabelText = true;
        await design.RefreshLabelsAsync();

        Assert.Equal(1, _labelScans);
    }

    [Fact]
    public async Task The_last_report_opened_wins_when_two_openings_overlap()
    {
        DesignViewModel design = NewDesign();
        ReportEntry first = Report("First", ("Report", Rdl)), second = Report("Second", ("Other", Rdl));

        Task one = design.OpenAsync(first);
        Task two = design.OpenAsync(second);
        await Task.WhenAll(one, two);

        Assert.Equal("Second", design.Report?.Name);
        Assert.Equal("Other", design.SelectedDesign?.Name);
    }

    private ReportEntry ReportWith(string dataSets, string parameters, params (string Name, string? Text)[] designs)
    {
        string path = _folder.WriteReport("Pkg", "Model", "Invoice", TestRdl.AxReportWith("Invoice", dataSets, parameters, designs));
        return new ReportEntry("Invoice", "Model", "Pkg", path);
    }

    [Fact]
    public async Task Report_data_comes_from_the_report_element_whatever_the_design_lists()
    {
        // The second design lists no dataset and no parameter, as designs after the first often do.
        string second = TestRdl.Report2016(string.Empty,
            TestRdl.Tablix("Grid", "Lines", "=Fields!Amount.Value", "=Sum(Fields!Total.Value, \"Totals\") & Parameters!Company.Value"));
        DesignViewModel design = NewDesign();
        await design.OpenAsync(ReportWith(
            TestRdl.AxDataSet("Lines", "Id", "Amount:System.Double") + TestRdl.AxDataSet("Totals", "Total:System.Decimal"),
            TestRdl.AxParameter("AX_PartitionKey", hidden: true) + TestRdl.AxParameter("Company"),
            ("Report", Rdl), ("Second", second)));

        design.SelectedDesign = design.Designs[1];

        Assert.Equal(new[] { "Lines", "Totals", "Parameters" }, design.Data.Select(n => n.Name));
        Assert.Equal(new[] { "Id (2)", "Amount (1)" }, design.Data[0].Children.Select(n => n.Title));
        Assert.Equal("Double", design.Data[0].Children[1].Detail);
        Assert.Equal(new[] { "Total (1)" }, design.Data[1].Children.Select(n => n.Title));       // scope "Totals", unknown to the RDL
        Assert.Equal(new[] { "AX_PartitionKey (unused)", "Company (1)" }, design.Data[2].Children.Select(n => n.Title));
        Assert.Equal("String, hidden", design.Data[2].Children[0].Detail);

        design.SelectedItem = design.Document!.FindItem("B");
        Assert.Contains("Fields!Total.Value  (Totals, scope \"Totals\")", design.SelectedReferences);
    }

    private static string Hidden(string textbox) =>
        textbox.Replace("</Textbox>", "<Visibility><Hidden>=Fields!Id.Value = \"\"</Hidden></Visibility></Textbox>");

    [Fact]
    public async Task The_expression_chosen_stays_chosen_on_items_that_have_the_same_property()
    {
        string rdl = TestRdl.Report2016(TestRdl.DataSet("Lines", "Id"),
            Hidden(TestRdl.Textbox("One", "=Fields!Id.Value", "0in", "0in", "1in", "0.25in")) +
            TestRdl.Textbox("Two", "=\"x\"", "0.5in", "0in", "1in", "0.25in") +
            Hidden(TestRdl.Textbox("Three", "=Fields!Id.Value & \"!\"", "1in", "0in", "1in", "0.25in")));
        DesignViewModel design = await OpenAsync(rdl);

        design.SelectedItem = design.Document!.FindItem("One");
        Assert.Equal("Paragraphs/Paragraph/TextRuns/TextRun/Value", design.SelectedExpression?.Property);
        design.SelectedExpression = design.SelectedExpressions.Single(u => u.Property == "Visibility/Hidden");

        design.SelectedItem = design.Document.FindItem("Two");       // no Hidden: its Hidden slot stays chosen, to be set
        Assert.Null(design.SelectedExpression);
        Assert.Equal(("Visibility/Hidden", "(false)"), (design.SelectedSlot?.Key, design.SelectedSlot?.Shown));

        design.SelectedItem = design.Document.FindItem("Three");     // Hidden again: kept from the choice on One
        Assert.Equal("Visibility/Hidden", design.SelectedExpression?.Property);
    }
}
