using System.Xml;
using D365KnowledgeBase.Reports;
using D365SSRSTool.Contracts;
using D365SSRSTool.Core.Catalog;
using D365SSRSTool.Core.Design;
using D365SSRSTool.Core.ViewModels;

namespace D365SSRSTool.Tests;

/// <summary>
/// The kinds Add offers beyond a textbox: tables, matrices, lists, charts, gauges and subreports, each asked what it
/// shows, then added in one undo step where SSRS takes it. Each was checked against the RDL schemas and rendered with
/// LocalReport when it was written (not repeated here); Save checks the schema every time.
/// </summary>
public sealed class DesignAddTests : IDisposable
{
    private readonly FakePackagesFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    private static string Field(string name, string type) =>
        $"<Field Name=\"{name}\"><DataField>{name}</DataField><rd:TypeName>System.{type}</rd:TypeName></Field>";

    private static string DataSet(string name, string fields) =>
        $"<DataSet Name=\"{name}\"><Query><DataSourceName>Src</DataSourceName><CommandText>x</CommandText></Query><Fields>{fields}</Fields></DataSet>";

    private static readonly string Sales = DataSet("Sales", Field("Id", "String") + Field("NetAmount", "Decimal") + Field("Item", "String") + Field("Qty", "Int32"));

    // T: a header row over the group Lines (by Id); D: a table with a details group, both on Sales. Header holds a page header item.
    private static string Rdl(string? dataSets = null) => TestRdl.Report2016(dataSets ?? Sales,
        TestRdl.Tablix("T", "Sales", "=Fields!Id.Value", "=Fields!NetAmount.Value", "0in", "0in")
        + TestRdl.LinesTable(secondDetailRow: false).Replace("<DataSetName>Lines</DataSetName><Top>0in</Top>", "<DataSetName>Sales</DataSetName><Top>1in</Top>")
        + TestRdl.Textbox("Free", "Free", "2in", "0in", "1in", "0.25in"),
        TestRdl.Textbox("InHeader", "Page", "0in", "0in", "1in", "0.25in"), TestRdl.Parameter("Company") + TestRdl.Parameter("Year"));

    private async Task<DesignViewModel> OpenAsync(string? rdl = null)
    {
        _folder.AddModel("Pkg", "Model", customizable: true);
        string path = _folder.WriteReport("Pkg", "Model", "Invoice", TestRdl.AxReport("Invoice", ("Report", rdl ?? Rdl())));
        var design = new DesignViewModel(new LabelTextService((_, _) => _ => null))
        {
            PackagesFolder = _folder.Root,
            ValidateRdl = (_, _) => Task.FromResult(new ValidateResponse { Schema = RdlNamespaces.Rdl2016 }),
        };
        await design.OpenAsync(new ReportEntry("Invoice", "Model", "Pkg", path));
        return design;
    }

    private static DesignViewModel Select(DesignViewModel design, string item)
    {
        design.SelectedItem = design.Document!.FindItem(item);
        return design;
    }

    /// <summary>The dialog Add opens for <paramref name="kind"/>.</summary>
    private static ItemDraftViewModel Ask(DesignViewModel design, string kind)
    {
        ItemDraft? asked = null;
        void Requested(object? sender, ItemDraft draft) => asked = draft;
        design.ItemRequested += Requested;
        Assert.Null(design.AddItem(kind));
        design.ItemRequested -= Requested;
        return new ItemDraftViewModel(design, asked!);
    }

    private static ItemInputChoice Input(ItemDraftViewModel dialog, ItemInput input) => dialog.Inputs.Single(i => i.Input == input);

    private static string? Text(RdlReportItem item, string element) => item.Element.SelectSingleNode($".//*[local-name()='{element}']")?.InnerText;

    [Fact]
    public async Task Every_kind_of_the_list_is_added_or_asks_first()
    {
        Assert.Equal(["Textbox", "Rectangle", "Line", "Image", "Table", "Matrix", "List", "Chart", "Data bar", "Sparkline", "Gauge", "Indicator", "Subreport"],
                     DesignViewModel.AddableKinds);
        foreach (string kind in DesignViewModel.AddableKinds)
        {
            DesignViewModel design = Select(await OpenAsync(), "Free");
            var asked = new List<string>();
            design.ItemRequested += (_, draft) => asked.Add(draft.Name);
            design.TableRequested += (_, draft) => asked.Add(draft.Name);
            Assert.Null(design.AddItem(kind));
            Assert.Equal(asked.Count == 0, design.History.CanUndo);              // nothing is added before it is answered
            Assert.Equal(kind is not ("Textbox" or "Rectangle" or "Line"), asked.Count == 1);
        }
    }

    [Theory]
    [InlineData("Matrix", "Tablix", "Matrix1", "=Sum(Fields!NetAmount.Value)")]
    [InlineData("List", "Tablix", "List1", null)]
    [InlineData("Chart", "Chart", "Chart1", "=Sum(Fields!NetAmount.Value)")]
    [InlineData("Data bar", "Chart", "DataBar1", "=Sum(Fields!NetAmount.Value)")]
    [InlineData("Sparkline", "Chart", "Sparkline1", "=Sum(Fields!NetAmount.Value)")]
    [InlineData("Gauge", "GaugePanel", "Gauge1", "=Sum(Fields!NetAmount.Value)")]
    [InlineData("Indicator", "GaugePanel", "Indicator1", "=Sum(Fields!NetAmount.Value)")]
    public async Task What_the_dialog_starts_with_adds_the_item_below_the_one_selected(string kind, string element, string name, string? value)
    {
        DesignViewModel design = Select(await OpenAsync(), "Free");
        string before = design.CurrentDesignText()!;
        ItemDraftViewModel dialog = Ask(design, kind);
        Assert.Equal((name, "Sales", false), (dialog.Name, dialog.DataSet, dialog.CanChooseDataSet));

        Assert.True(dialog.Add(), dialog.Outcome);
        RdlReportItem added = design.SelectedItem!;
        Assert.Equal((element, name, "Sales", "2.28125in"), (added.Kind, added.Name, added.DataSetName, added.Top));
        Assert.NotNull(design.Layout!.Find(added));
        if (value is not null) Assert.Contains(value, added.Element.InnerText);
        Assert.DoesNotContain("xmlns", added.Element.OuterXml.Replace($"xmlns=\"{RdlNamespaces.Rdl2016}\"", "").Replace($"xmlns:rd=\"{RdlNamespaces.ReportDesigner}\"", ""));
        Assert.Equal($"{name} added", design.History.UndoTitle);
        design.Undo();
        Assert.Equal(before, design.CurrentDesignText());
    }

    [Fact]
    public async Task A_chart_shows_the_fields_named_and_calls_its_axes_after_them()
    {
        DesignViewModel design = Select(await OpenAsync(), "Free");
        ItemDraftViewModel dialog = Ask(design, "Chart");
        Assert.Equal("=Fields!Id.Value", Input(dialog, ItemInput.Category).Text);
        Assert.Equal(["=Sum(Fields!NetAmount.Value)", "=Sum(Fields!Qty.Value)", "=Count(Fields!Id.Value)", "=Count(Fields!Item.Value)"],
                     Input(dialog, ItemInput.Value).Choices);

        Input(dialog, ItemInput.Type).Text = "Doughnut";
        Input(dialog, ItemInput.Category).Text = "item";                         // a field's name does, whatever its case
        Input(dialog, ItemInput.Value).Text = "Qty";
        Input(dialog, ItemInput.Title).Text = "Sold & kept";
        Assert.True(dialog.Add(), dialog.Outcome);
        RdlReportItem chart = design.SelectedItem!;
        Assert.Equal(("Shape", "Doughnut"), (Text(chart, "Type"), Text(chart, "Subtype")));
        Assert.Equal(("=Fields!Item.Value", "=Sum(Fields!Qty.Value)"), (Text(chart, "GroupExpression"), Text(chart, "Y")));
        Assert.Equal(["Item", "Item", "Qty", "Qty", "Sold & kept", "No Data Available"],
                     chart.Element.SelectNodes(".//*[local-name()='Caption']")!.Cast<XmlNode>().Select(c => c.InnerText));
        Assert.Null(Text(chart, "LegendText"));                                 // the legend of a round chart names its categories
        Assert.Equal(["=Fields!Item.Value", "=Fields!Item.Value", "=Sum(Fields!Qty.Value)"], design.ExpressionSlots.Select(s => s.Text).Where(t => t?.StartsWith('=') == true).Order());
    }

    [Fact]
    public async Task A_single_series_has_its_legend_name_where_Visual_Studio_keeps_it()
    {
        DesignViewModel design = Select(await OpenAsync(), "Free");
        Assert.True(Ask(design, "Chart").Add());
        Assert.Equal(("Net Amount", "Net Amount"), (Text(design.SelectedItem!, "LegendText"), Text(design.SelectedItem!, "ChartSeriesHierarchy")));

        ItemDraftViewModel grouped = Ask(Select(design, "Free"), "Chart");
        Input(grouped, ItemInput.Series).Text = "Item";
        Assert.True(grouped.Add(), grouped.Outcome);
        Assert.Null(Text(design.SelectedItem!, "LegendText"));                  // each series is named after its group
        Assert.True(Ask(Select(design, "Free"), "Sparkline").Add());
        Assert.Null(Text(design.SelectedItem!, "LegendText"));                  // no legend
    }

    [Fact]
    public async Task What_the_dataset_lacks_is_refused_and_the_dialog_stays()
    {
        DesignViewModel design = Select(await OpenAsync(), "Free");
        ItemDraftViewModel dialog = Ask(design, "Chart");
        void Refused(ItemInput input, string text, string why)
        {
            string was = Input(dialog, input).Text;
            Input(dialog, input).Text = text;
            Assert.False(dialog.Add());
            Assert.Equal(why, dialog.Outcome);
            Input(dialog, input).Text = was;
        }
        Refused(ItemInput.Value, "=Sum(Fields!Price.Value)", "Value: Sales has no field Price.");
        Refused(ItemInput.Value, "Price", "Value: \"Price\" is neither a field of Sales nor an expression (=...).");
        Refused(ItemInput.Category, " ", "Category: nothing is chosen.");
        dialog.Name = "Free";
        Refused(ItemInput.Title, "", "The name Free is already used in this report.");
        Assert.False(design.History.CanUndo);
    }

    [Fact]
    public async Task In_a_cell_the_item_takes_the_textboxs_place_and_its_rows_share_one_scale()
    {
        DesignViewModel design = Select(await OpenAsync(), "B");                   // a row of the group Lines, by Id
        string before = design.CurrentDesignText()!;
        ItemDraftViewModel bar = Ask(design, "Data bar");
        Assert.Contains("in the cell of B", bar.Where);
        Assert.True(bar.Add(), bar.Outcome);
        RdlReportItem added = design.SelectedItem!;
        Assert.Null(design.Document!.FindItem("B"));
        Assert.True(design.Layout!.Find(added)!.InCell);
        Assert.Null(Text(added, "Top"));                                        // the cell sizes it
        Assert.Equal(("0", "=Max(Sum(Fields!NetAmount.Value), \"T\")", "T"), (Text(added, "Minimum"), Text(added, "Maximum"), Text(added, "SyncScope")));
        design.Undo();
        Assert.Equal(before, design.CurrentDesignText());

        // An indicator ranges over the rows; a sparkline does not start with what the row is grouped by.
        ItemDraftViewModel indicator = Ask(Select(design, "B"), "Indicator");
        Assert.Equal("", Input(indicator, ItemInput.Maximum).Text);
        Input(indicator, ItemInput.Type).Text = "Flags";
        Assert.True(indicator.Add(), indicator.Outcome);
        Assert.Equal(("T", "ThreeFlags"), (Text(design.SelectedItem!, "TransformationScope"), Text(design.SelectedItem!, "IconsSet")));
        Assert.Null(design.SelectedItem!.Element.SelectSingleNode(".//*[local-name()='StateIndicator']/*[local-name()='Style']"));  // outlined by a 2010 conversion
        design.Undo();
        Assert.Equal("=Fields!Item.Value", Input(Ask(Select(design, "B"), "Sparkline"), ItemInput.Category).Text);

        // Outside a tablix there are no rows to range over.
        ItemDraftViewModel alone = Ask(Select(design, "Free"), "Indicator");
        Assert.Equal(("0", "100"), (Input(alone, ItemInput.Minimum).Text, Input(alone, ItemInput.Maximum).Text));
        Input(alone, ItemInput.Maximum).Text = "";
        Assert.False(alone.Add());
        Assert.StartsWith("Maximum: outside a tablix", alone.Outcome, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Where_ssrs_takes_none_it_is_refused()
    {
        DesignViewModel design = Select(await OpenAsync(), "InHeader");
        foreach (string kind in new[] { "Table", "Chart", "Gauge", "Subreport" })
            Assert.StartsWith("SSRS takes no data region or subreport in the page header", design.AddItem(kind), StringComparison.Ordinal);
        Assert.Null(design.AddItem("Image"));                          // asked for

        // A details row is one record: nothing with groups of its own, but a data bar or a gauge.
        design = Select(await OpenAsync(), "D2");
        Assert.StartsWith("A chart groups its data, and the cell of D2 is in the details group Details", design.AddItem("Chart"), StringComparison.Ordinal);
        Assert.StartsWith("A sparkline groups", design.AddItem("Sparkline"), StringComparison.Ordinal);
        Assert.True(Ask(design, "Gauge").Add());

        // A tablix goes into a rectangle of the cell; an item other than a textbox is never replaced.
        Assert.StartsWith("Gauge1 fills a tablix cell", design.AddItem("Data bar"), StringComparison.Ordinal);
        Select(design, "B");
        Assert.Equal("B fills a tablix cell: add a rectangle there first, then a matrix into it.", design.AddItem("Matrix"));
        Assert.Null(design.AddItem("Rectangle"));
        Assert.True(Ask(design, "Matrix").Add());
        Assert.Equal("Rectangle1", design.SelectedItem!.Parent!.Name);
        // Its columns first, as RDL orders them; its rows not by Id, which the row around it is grouped by.
        Assert.Equal(["Matrix1_Id", "Matrix1_Item"], design.SelectedItem.Element.SelectNodes(".//*[local-name()='Group']/@Name")!.Cast<XmlAttribute>().Select(a => a.Value));
    }

    [Fact]
    public async Task The_dataset_is_chosen_outside_a_region_and_is_the_regions_inside_one()
    {
        string two = Sales + DataSet("Totals", Field("Code", "String") + Field("Sum", "Double"));
        DesignViewModel design = Select(await OpenAsync(Rdl(two)), "Free");
        ItemDraftViewModel dialog = Ask(design, "Matrix");
        Assert.Equal(["Sales", "Totals"], dialog.DataSets);
        dialog.DataSet = "Totals";                                              // its own fields
        Assert.Equal(("=Fields!Code.Value", "=Sum(Fields!Sum.Value)"), (Input(dialog, ItemInput.Rows).Text, Input(dialog, ItemInput.Value).Text));
        Assert.Equal(["Sales"], Ask(Select(design, "B"), "Gauge").DataSets);

        // A table: the same choice, then its fields.
        TableDraft? table = null;
        design.TableRequested += (_, draft) => table = draft;
        Assert.Null(Select(design, "Free").AddItem("Table"));
        var fields = new TableDraftViewModel(design, table!);
        Assert.True(fields.CanChooseDataSet);
        fields.Tick(["Item"]);
        fields.DataSet = "Totals";
        Assert.Empty(fields.Chosen);
        fields.Tick(["Sum", "Code"]);
        Assert.True(fields.Add(), fields.Outcome);
        Assert.Equal(("table1", "Totals", "2.28125in"), (design.SelectedItem!.Name, design.SelectedItem.DataSetName, design.SelectedItem.Top));
    }

    [Fact]
    public async Task With_nothing_selected_what_shows_data_goes_below_what_is_there()
    {
        DesignViewModel design = await OpenAsync();
        design.SelectedItem = null;
        Assert.True(Ask(design, "Chart").Add());
        Assert.Equal(("2.28125in", "0in"), (design.SelectedItem!.Top, design.SelectedItem.Left));
        design.SelectedItem = null;
        Assert.Null(design.AddItem("Textbox"));                                 // as before: small, moved from there
        Assert.Equal("0in", design.SelectedItem!.Top);

        // A new rectangle is empty: at its top; then below what it holds.
        Select(design, "Free");
        Assert.Null(design.AddItem("Rectangle"));
        Assert.True(Ask(design, "Gauge").Add());
        Assert.Equal(("Rectangle1", "0in"), (design.SelectedItem!.Parent?.Name, design.SelectedItem.Top));
        Assert.True(Ask(Select(design, "Rectangle1"), "Gauge").Add());
        Assert.Equal(("Gauge2", "Rectangle1"), (design.SelectedItem!.Name, design.SelectedItem.Parent?.Name));
        Assert.NotEqual("0in", design.SelectedItem.Top);
    }

    [Fact]
    public async Task A_group_or_row_selected_adds_beside_its_tablix()
    {
        DesignViewModel design = await OpenAsync();
        design.SelectLines(design.Document!.FindItem("T")!, TablixAxis.Row, 0, 0);
        Assert.Null(design.AddItem("Line"));
        Assert.Equal(("Line1", "0.78125in", (string?)null), (design.SelectedItem!.Name, design.SelectedItem.Top, design.SelectedItem.Parent?.Name));
    }

    [Fact]
    public async Task A_subreport_is_a_design_of_the_folder_given_the_parameters_both_have()
    {
        DesignViewModel design = Select(await OpenAsync(), "Free");
        string path = _folder.WriteReport("Pkg", "Model", "Notes", TestRdl.AxReportWith("Notes", "",
            TestRdl.AxParameterGroup("P", TestRdl.AxParameter("Company"), TestRdl.AxParameter("RecId")), ("Design1", Rdl()), ("Design2", Rdl())));
        design.ListReports = () => [new ReportEntry("Notes", "Model", "Pkg", path)];

        ItemDraftViewModel dialog = Ask(design, "Subreport");
        Assert.False(dialog.ReadsData);
        Assert.False(dialog.Add());
        Assert.Equal("Report: nothing is chosen.", dialog.Outcome);
        Input(dialog, ItemInput.Report).Text = "notes";
        Assert.Equal(["Design1", "Design2"], Input(dialog, ItemInput.Design).Choices);
        Input(dialog, ItemInput.Design).Text = "design2";
        Assert.True(dialog.Add(), dialog.Outcome);
        RdlReportItem added = design.SelectedItem!;
        Assert.Equal(("Subreport", "Notes.Design2"), (added.Kind, Text(added, "ReportName")));
        Assert.Equal("<Parameter Name=\"Company\"><Value>=Parameters!Company.Value</Value></Parameter>",
                     System.Text.RegularExpressions.Regex.Replace(added.Element.SelectSingleNode("*[local-name()='Parameters']")!.InnerXml, " xmlns=\"[^\"]*\"|\\s*\\n\\s*", ""));
        Assert.Contains("Notes.Design2. Not passed, this report having none of the name: RecId.", design.Status, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_older_schema_takes_no_indicator_and_shares_no_scale()
    {
        string rdl = Rdl().Replace(RdlNamespaces.Rdl2016, RdlNamespaces.Rdl2008).Replace("<ReportSections><ReportSection>", "").Replace("</ReportSection></ReportSections>", "");
        DesignViewModel design = Select(await OpenAsync(rdl), "B");
        Assert.StartsWith("Indicators came with RDL 2010", design.AddItem("Indicator"), StringComparison.Ordinal);
        Assert.True(Ask(design, "Data bar").Add());
        Assert.Null(Text(design.SelectedItem!, "Maximum"));                     // an aggregate of an aggregate came with 2010 too
    }
}
