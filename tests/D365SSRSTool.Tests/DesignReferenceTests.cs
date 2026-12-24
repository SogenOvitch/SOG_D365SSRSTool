using D365KnowledgeBase.Reports;
using D365SSRSTool.Contracts;
using D365SSRSTool.Core.Catalog;
using D365SSRSTool.Core.Design;
using D365SSRSTool.Core.ViewModels;

namespace D365SSRSTool.Tests;

/// <summary>What the reference beside the expression editor lists of the report: its data, and the links to D365's forms.</summary>
public sealed class DesignReferenceTests : IDisposable
{
    private readonly FakePackagesFolder _folder = new();

    // Lines, read by the table Lines, and Header, read by the textbox Title outside it.
    private static readonly string Rdl = TestRdl.Report2016(
        "<DataSet Name=\"Lines\"><Query><DataSourceName>AutoGen__ReportDataProvider</DataSourceName><CommandText /></Query><Fields>" +
        "<Field Name=\"Name\"><DataField>Name</DataField><rd:TypeName>System.String</rd:TypeName></Field>" +
        "<Field Name=\"Amount\"><DataField>Amount</DataField><rd:TypeName>System.Decimal</rd:TypeName></Field></Fields></DataSet>" +
        TestRdl.DataSet("Header", "Company"),
        TestRdl.LinesTable() + TestRdl.Textbox("Title", "Invoice", "1in", "0in", "2in", "0.3in"));

    public void Dispose() => _folder.Dispose();

    private async Task<DesignViewModel> OpenAsync()
    {
        _folder.AddModel("Pkg", "Model", customizable: true);
        string path = _folder.WriteReport("Pkg", "Model", "Invoice", TestRdl.AxReport("Invoice", ("Report", Rdl)));
        var design = new DesignViewModel(new LabelTextService((_, _) => _ => null))
        {
            PackagesFolder = _folder.Root,
            ValidateRdl = (_, _) => Task.FromResult(new ValidateResponse { Schema = RdlNamespaces.Rdl2016 }),
        };
        await design.OpenAsync(new ReportEntry("Invoice", "Model", "Pkg", path));
        await design.Reference.LoadAsync();
        return design;
    }

    private static ExpressionCategory? Category(DesignViewModel design, string title) => design.Reference.Categories.FirstOrDefault(c => c.Title == title);

    [Fact]
    public async Task Every_dataset_is_listed_whatever_the_item_reads()
    {
        DesignViewModel design = await OpenAsync();
        design.SelectedItem = design.Document!.FindItem("D1");                       // a cell of the table on Lines
        Assert.Equal(["Constants", "Built-in Fields", "Fields (Lines)", "Datasets / Lines", "Datasets / Header", "Operators / Arithmetic"],
                     design.Reference.Categories.Select(c => c.Title).Where(t => t != "Parameters").Take(6));
        Assert.Equal(["Fields!Name.Value", "Fields!Amount.Value"], Category(design, "Fields (Lines)")!.Items.Select(i => i.Insert));
        Assert.Equal(["First(Name)", "Sum(Amount)", "First(Amount)"], Category(design, "Datasets / Lines")!.Items.Select(i => i.Name));
        Assert.Equal("First(Fields!Company.Value, \"Header\")", Assert.Single(Category(design, "Datasets / Header")!.Items).Insert);
        Assert.Equal("Sum(Fields!Amount.Value, \"Lines\") As Decimal", Category(design, "Datasets / Lines")!.Items[1].Syntax);

        // Outside the table no dataset is in scope; the choice made in the list stays.
        design.Reference.SelectedCategory = Category(design, "Datasets / Lines");
        design.Reference.SelectedItem = design.Reference.Items[2];
        design.SelectedItem = design.Document.FindItem("Title");
        Assert.Null(Category(design, "Fields (Lines)"));
        Assert.Equal(("Datasets / Lines", "First(Amount)"), (design.Reference.SelectedCategory!.Title, design.Reference.SelectedItem!.Name));

        design.Reference.Search = "company";
        Assert.Contains("First(Company)", design.Reference.Items.Select(i => i.Name));
    }

    [Fact]
    public async Task A_group_s_variable_is_listed_once_there()
    {
        DesignViewModel design = await OpenAsync();
        Assert.Null(Category(design, "Variables"));
        Assert.True(design.SelectGroup("Details"));
        Assert.Null(design.EditProperty(design.Properties.Single(p => p.Name == "Add variable"), "Rate"));
        ExpressionItem rate = Assert.Single(Category(design, "Variables")!.Items);
        Assert.Equal(("Variables!Rate.Value", "A variable of the group Details: known inside it only."), (rate.Insert, rate.Description));
    }

    [Fact]
    public async Task Links_to_D365_are_listed_last()
    {
        DesignViewModel design = await OpenAsync();
        ExpressionCategory links = design.Reference.Categories[^1];
        Assert.Equal("Functions / Links to D365", links.Title);
        Assert.Equal(["Any menu item"], links.Items.Select(i => i.Name));                 // no ApplicationSuite in this folder
        design.Reference.Search = "generatedrill";                                       // its function, as Visual Studio names it
        Assert.Equal(["Any menu item"], design.Reference.Items.Select(i => i.Name));

        ExpressionItem link = Assert.Single(DrillThroughFunctions.Of(typeof(DrillThroughProvider)));
        Assert.Equal("DrillInventSizeId", link.Name);
        Assert.Equal("DrillInventSizeId(_reportContext As String, _inventSizeId As String, _inventItemId As String) As String", link.Syntax);
        Assert.Equal("DrillThroughProvider.DrillInventSizeId(Parameters!AX_ReportContext.Value, ", link.Insert);
        Assert.Contains("add inventSizeId, then inventItemId, and close", link.Description);
    }

    [CorpusFact]
    public void Microsoft_s_functions_are_read_from_its_assembly()
    {
        IReadOnlyList<ExpressionItem> links = DrillThroughFunctions.Read(DrillThroughFunctions.AssemblyPath(CorpusFactAttribute.Folder!));
        Assert.True(links.Count > 100, $"{links.Count} functions");
        Assert.Equal("DrillCustAccount(reportContext As String, custAccount As String) As String", links.Single(l => l.Name == "DrillCustAccount").Syntax);
    }

    // The shape of Microsoft's class.
    private static class DrillThroughProvider
    {
        public static string DrillInventSizeId(string _reportContext, string _inventSizeId, string _inventItemId) => _reportContext + _inventSizeId + _inventItemId;
        public static string Join(string left, string right) => left + right;
    }
}
