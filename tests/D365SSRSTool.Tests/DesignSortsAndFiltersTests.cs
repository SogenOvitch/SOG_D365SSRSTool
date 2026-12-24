using System.Xml;
using D365KnowledgeBase.Reports;
using D365SSRSTool.Contracts;
using D365SSRSTool.Core.Catalog;
using D365SSRSTool.Core.Design;
using D365SSRSTool.Core.ViewModels;

namespace D365SSRSTool.Tests;

/// <summary>The sorts and filters of a whole table, with the rows its groups have; and what a filter's constant is.</summary>
public sealed class DesignSortsAndFiltersTests : IDisposable
{
    private readonly FakePackagesFolder _folder = new();

    private static string Field(string name, string type) => $"<Field Name=\"{name}\"><DataField>{name}</DataField><rd:TypeName>System.{type}</rd:TypeName></Field>";

    private static readonly string Rdl = TestRdl.Report2016(
        "<DataSet Name=\"Lines\"><Query><DataSourceName>Src</DataSourceName><CommandText /></Query><Fields>" +
        Field("Name", "String") + Field("Amount", "Decimal") + Field("Qty", "Int32") + Field("Open", "Boolean") + Field("Due", "DateTime") + "</Fields></DataSet>",
        TestRdl.LinesTable());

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
        design.SelectedItem = design.Document!.AllItems().Single(i => i.Kind == "Tablix");
        return design;
    }

    private static void Set(DesignViewModel design, string row, string value) => Assert.Null(design.EditProperty(design.Properties.Single(p => p.Name.Trim() == row), value));

    private static string? Value(DesignViewModel design, string row) => design.Properties.SingleOrDefault(p => p.Name.Trim() == row)?.Value;

    private static string Own(DesignViewModel design, string element) =>
        design.SelectedItem!.Element.ChildNodes.OfType<XmlElement>().SingleOrDefault(e => e.LocalName == element)?.InnerXml.Replace($" xmlns=\"{RdlNamespaces.Rdl2016}\"", "") ?? "";

    [Fact]
    public async Task A_table_is_sorted_and_filtered_as_visual_studio_writes_it()
    {
        DesignViewModel design = await OpenAsync();
        string before = design.Document!.ToText();
        Set(design, "Add sort", "=Fields!Name.Value");
        Assert.Equal("Changed Lines: sorted by =Fields!Name.Value.", design.Status.Replace(design.SelectedItem!.Name, "Lines"));
        Set(design, "Direction", "descending");
        Set(design, "Add filter", "=Fields!Amount.Value");
        Assert.Equal("The filter on =Fields!Amount.Value (Equal) takes one value. Not applied until then.", design.Status);
        Assert.Equal("", Own(design, "Filters"));
        Set(design, "Operator", "GreaterThan");
        Set(design, "Value", "100");

        Assert.Equal("<SortExpression><Value>=Fields!Name.Value</Value><Direction>Descending</Direction></SortExpression>", Own(design, "SortExpressions"));
        Assert.Equal("<Filter><FilterExpression>=Fields!Amount.Value</FilterExpression><Operator>GreaterThan</Operator><FilterValues><FilterValue DataType=\"Float\">100</FilterValue></FilterValues></Filter>",
                     Own(design, "Filters"));
        string[] order = [.. design.SelectedItem.Element.ChildNodes.OfType<XmlElement>().Select(e => e.LocalName)];
        Assert.Equal(["DataSetName", "Filters", "SortExpressions"], order.SkipWhile(n => n != "DataSetName").Take(3));

        // The bottom pane has them once, not again among the other expressions.
        Assert.Single(design.ExpressionSlots, s => s.Text == "=Fields!Name.Value" && s.Name.StartsWith("Sort", StringComparison.Ordinal));
        Assert.Single(design.ExpressionSlots, s => s.Text == "100");
        design.SelectedSlot = design.ExpressionSlots.Single(s => s.Text == "100");
        design.ExpressionDraft = "=Parameters!Least.Value";
        Assert.Null(design.ApplyExpressionDraft());
        Assert.Contains("<FilterValue>=Parameters!Least.Value</FilterValue>", Own(design, "Filters"));

        Set(design, "Sort 1", "");
        Set(design, "Filter 1", "");
        Assert.Equal(("", ""), (Own(design, "Filters"), Own(design, "SortExpressions")));
        while (design.History.CanUndo) design.Undo();
        Assert.Equal(before, design.Document.ToText());
    }

    [Fact]
    public async Task The_group_s_filters_are_not_the_table_s()
    {
        DesignViewModel design = await OpenAsync();
        Set(design, "Add filter", "=Fields!Name.Value");
        Assert.NotNull(Value(design, "Filter 1"));
        Assert.True(design.SelectGroup("Details"));
        Assert.Null(Value(design, "Filter 1"));                                     // the incomplete one was the table's
        Set(design, "Add filter", "=Fields!Qty.Value");
        Set(design, "Value", "3");
        design.SelectedItem = design.Document!.AllItems().Single(i => i.Kind == "Tablix");
        Assert.Null(Value(design, "Filter 1"));
        Assert.Equal("", Own(design, "Filters"));
        Assert.Contains("<FilterValue DataType=\"Integer\">3</FilterValue>", design.Document.ToText());
    }

    [Theory]
    [InlineData("=Fields!Name.Value", "Equal", "5", null)]
    [InlineData("=Fields!Qty.Value", "Equal", "5", "Integer")]
    [InlineData("=Fields!Amount.Value", "Equal", "5.5", "Float")]
    [InlineData("=Sum(Fields!Amount.Value)", "Equal", "5", "Float")]
    [InlineData("=Count(Fields!Name.Value)", "Equal", "5", "Integer")]
    [InlineData("=Fields!Open.Value", "Equal", "true", "Boolean")]
    [InlineData("=Fields!Due.Value", "Equal", "2026-12-31", "DateTime")]
    [InlineData("=Fields!Name.Value", "TopN", "5", "Integer")]
    [InlineData("=Fields!Qty.Value", "Like", "5*", null)]
    [InlineData("=Fields!Qty.Value + 1", "Equal", "5", null)]
    [InlineData("=Fields!Qty.Value", "Equal", "=5", null)]
    public async Task A_constant_is_what_the_field_is(string expression, string op, string value, string? type)
    {
        DesignViewModel design = await OpenAsync();
        Set(design, "Add filter", expression);
        Set(design, "Operator", op);
        Set(design, "Value", value);
        Assert.EndsWith(type is null ? $"<FilterValue>{value}</FilterValue></FilterValues></Filter>" : $"<FilterValue DataType=\"{type}\">{value}</FilterValue></FilterValues></Filter>",
                        Own(design, "Filters"));
        Assert.Equal(value.StartsWith('=') ? null : type ?? "Text", Value(design, "Value type"));
    }

    [Fact]
    public async Task A_constant_is_checked_and_its_type_can_be_changed()
    {
        DesignViewModel design = await OpenAsync();
        Set(design, "Add filter", "=Fields!Qty.Value");
        Set(design, "Value", "many");
        Assert.Equal("\"many\" is not a whole number: type one, or an expression (=...). Not applied until then.", design.Status);
        Assert.Equal("", Own(design, "Filters"));
        Set(design, "Value type", "text");
        Assert.Contains("<FilterValue>many</FilterValue>", Own(design, "Filters"));
        Set(design, "Value", "some");                                               // stays text, as chosen
        Assert.Contains("<FilterValue>some</FilterValue>", Own(design, "Filters"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_filters_there_keep_their_types_when_another_changes(bool ofGroup)
    {
        const string There = "<Filter><FilterExpression>=Fields!Qty.Value</FilterExpression><Operator>In</Operator><FilterValues><FilterValue DataType=\"Integer\">1</FilterValue><FilterValue DataType=\"Integer\">2</FilterValue></FilterValues></Filter>" +
                             "<Filter><FilterExpression>=Fields!Name.Value</FilterExpression><Operator>NotEqual</Operator><FilterValues><FilterValue /></FilterValues></Filter>";
        string rdl = ofGroup ? Rdl.Replace("<Group Name=\"Details\" />", $"<Group Name=\"Details\"><Filters>{There}</Filters></Group>").Replace("<Group Name=\"Details\"/>", $"<Group Name=\"Details\"><Filters>{There}</Filters></Group>")
                             : Rdl.Replace("<DataSetName>Lines</DataSetName>", $"<DataSetName>Lines</DataSetName><Filters>{There}</Filters>");
        Assert.NotEqual(Rdl, rdl);
        DesignViewModel design = await OpenAsync(rdl);
        if (ofGroup) Assert.True(design.SelectGroup("Details"));

        Set(design, "Add filter", "=Fields!Open.Value");
        Assert.Null(design.EditProperty(design.Properties.Last(p => p.Name == "  Value"), "true"));

        string text = design.Document!.Xml.OuterXml.Replace("<FilterValue></FilterValue>", "<FilterValue />");
        Assert.Contains(There, text);
        Assert.Contains("<FilterValue DataType=\"Boolean\">true</FilterValue>", text);
    }
}
