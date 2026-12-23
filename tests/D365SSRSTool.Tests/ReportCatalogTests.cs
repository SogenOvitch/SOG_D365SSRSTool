using D365SSRSTool.Core.Catalog;

namespace D365SSRSTool.Tests;

public sealed class ReportCatalogTests : IDisposable
{
    private readonly FakePackagesFolder _packages = new FakePackagesFolder()
        .AddModel("ApplicationSuite", "Foundation", "SalesInvoice", "CustAccountStatement")
        .AddModel("SOG", "SOG_Reports", "SOG_SSRSReport", "SOG_FreeTextInvoice")
        .AddModel("SOG", "SOG_Empty");

    public void Dispose() => _packages.Dispose();

    [Fact]
    public void Lists_every_report_sorted_by_name()
    {
        ReportCatalog catalog = ReportCatalog.Load(_packages.Root);

        Assert.Equal(["CustAccountStatement", "SalesInvoice", "SOG_FreeTextInvoice", "SOG_SSRSReport"],
                     catalog.Reports.Select(r => r.Name));
        ReportEntry invoice = catalog.Reports.Single(r => r.Name == "SOG_FreeTextInvoice");
        Assert.Equal("SOG_Reports", invoice.Model);
        Assert.Equal("SOG", invoice.Package);
        Assert.True(File.Exists(invoice.FilePath));
    }

    [Fact]
    public void Lists_only_models_that_hold_reports()
    {
        ReportCatalog catalog = ReportCatalog.Load(_packages.Root);

        Assert.Equal(["Foundation", "SOG_Reports"], catalog.Models);
    }

    [Theory]
    [InlineData(null, null, 4)]
    [InlineData("", "", 4)]
    [InlineData("sog_reports", null, 2)]
    [InlineData(null, "invoice", 2)]
    [InlineData("Foundation", " INVOICE ", 1)]
    [InlineData("Foundation", "nothing", 0)]
    public void Filters_by_model_and_name_ignoring_case(string? model, string? text, int expected)
    {
        ReportCatalog catalog = ReportCatalog.Load(_packages.Root);

        Assert.Equal(expected, catalog.Filter(model, text).Count());
    }
}
