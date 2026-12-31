using D365KnowledgeBase.Reports;
using D365SSRSTool.Contracts;
using D365SSRSTool.Core.Catalog;
using D365SSRSTool.Core.Design;
using D365SSRSTool.Core.Preview;
using D365SSRSTool.Core.ViewModels;

namespace D365SSRSTool.Tests;

/// <summary>A report created in one of the models that can be changed, then listed and selected.</summary>
public sealed class NewReportTests : IDisposable
{
    private readonly FakePackagesFolder _folder = new();
    private readonly List<CreateReportRequest> _requests = [];

    public void Dispose() => _folder.Dispose();

    private NewReportViewModel New(IReadOnlyList<ReportEntry>? reports = null, Func<CreateReportRequest, CreateReportResponse>? answer = null)
    {
        _folder.AddModel("Pkg", "Mine", true);
        _folder.AddModel("Pkg", "Another", true);
        _folder.AddModel("Application", "Microsoft", false);
        return new NewReportViewModel(NewReportViewModel.ModelsOf(_folder.Root), reports ?? [], new NewDataSetViewModel(null), (request, _, _) =>
        {
            _requests.Add(request);
            return Task.FromResult((answer ?? (r => new CreateReportResponse { Succeeded = true, File = Path.Combine(r.ModelFolder, "AxReport", r.Report + ".xml") }))(request));
        }, "mine");
    }

    [Fact]
    public async Task It_goes_into_a_model_that_can_be_changed_with_a_design_the_tool_opens()
    {
        NewReportViewModel report = New();
        Assert.Equal(["Another", "Mine"], report.Models.Select(m => m.Name));
        Assert.Equal("Mine", report.Model?.Name);                                // the one proposed
        report.Name = "MyInvoice";
        report.Page = NewDesignPage.All.Single(p => p.Name == "A4 landscape");
        report.DataSet.Source = "MyInvoiceDP.MyInvoiceTmp";

        Assert.True(await report.CreateAsync(), report.Outcome);

        CreateReportRequest request = _requests.Single();
        Assert.EndsWith(@"\Pkg\Mine", request.ModelFolder);
        Assert.Equal(("MyInvoice", "Report", "MyInvoice"), (request.Report, request.Design, request.DataSet!.Name));
        RdlDocument design = RdlDocument.Parse(request.DesignText);
        Assert.Equal(RdlNamespaces.Rdl2016, design.Xml.DocumentElement!.NamespaceURI);
        Assert.Contains("xmlns:rd=\"http://schemas.microsoft.com/SQLServer/reporting/reportdesigner\"", request.DesignText);   // Visual Studio refuses a design without it
        Assert.Contains("<Width>27.7cm</Width>", request.DesignText);            // the page without its margins
        Assert.Equal(("MyInvoice", "Mine", "Pkg"), (report.Created!.Name, report.Created.Model, report.Created.Package));
    }

    [Fact]
    public async Task What_is_missing_or_taken_is_said_and_the_engine_is_not_asked()
    {
        NewReportViewModel report = New([new ReportEntry("SalesInvoice", "ApplicationSuite", "ApplicationSuite", "x")]);
        Assert.StartsWith("Give the report a name", report.Problem());
        report.Name = "salesinvoice";
        Assert.Equal("There is a report SalesInvoice already, in ApplicationSuite.", report.Problem());
        report.Name = "MyInvoice";
        Assert.Equal("Choose what the dataset reads.", report.Problem());
        report.HasDataSet = false;
        Assert.Null(report.Problem());
        report.DesignName = "My design";
        Assert.False(await report.CreateAsync());
        Assert.StartsWith("Give the design a name", report.Outcome);
        Assert.Empty(_requests);
    }

    [Fact]
    public async Task What_the_engine_warned_of_is_kept_for_after_the_creation()
    {
        NewReportViewModel report = New(answer: r => new CreateReportResponse { Succeeded = true, File = "x", Messages = ["Info: a detail", "Warning: read from the metadata."] });
        report.Name = "MyInvoice";
        report.HasDataSet = false;

        Assert.True(await report.CreateAsync());

        Assert.Equal("read from the metadata.", report.Notice);
        Assert.Empty(report.Outcome);
    }

    [Fact]
    public async Task Why_the_engine_could_not_is_shown()
    {
        NewReportViewModel report = New(answer: _ => new CreateReportResponse { Messages = ["Error: Unable to locate the class named NopeDP."] });
        report.Name = "MyInvoice";
        report.HasDataSet = false;

        Assert.False(await report.CreateAsync());

        Assert.Equal("Error: Unable to locate the class named NopeDP.", report.Outcome);
        Assert.Null(report.Created);
        Assert.True(report.IsIdle);
    }

    [Fact]
    public async Task The_explorer_lists_it_and_selects_it_whatever_the_filter()
    {
        _folder.AddModel("Pkg", "Model", true);
        _folder.AddModel("Pkg", "Mine", true);
        _folder.WriteReport("Pkg", "Model", "Invoice", TestRdl.AxReport("Invoice", ("Report", "x")));
        var explorer = new ExplorerViewModel { PackagesFolder = _folder.Root };
        await explorer.LoadAsync();
        explorer.SelectedModel = "Model";
        explorer.SearchText = "invoice";
        var created = new ReportEntry("Zoo", "Mine", "Pkg", _folder.WriteReport("Pkg", "Mine", "Zoo", TestRdl.AxReport("Zoo", ("Report", "x"))));

        explorer.Add(created);

        Assert.Equal(["Invoice", "Zoo"], explorer.Reports.Select(r => r.Name));
        Assert.Same(created, explorer.SelectedReport);
        Assert.Contains("Mine", explorer.Models);
    }
}
