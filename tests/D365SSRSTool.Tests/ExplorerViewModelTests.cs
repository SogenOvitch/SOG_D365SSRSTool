using D365SSRSTool.Core.Catalog;
using D365SSRSTool.Core.ViewModels;

namespace D365SSRSTool.Tests;

public sealed class ExplorerViewModelTests : IDisposable
{
    private readonly FakePackagesFolder _packages = new FakePackagesFolder()
        .AddModel("ApplicationSuite", "Foundation", "SalesInvoice", "CustAccountStatement")
        .AddModel("SOG", "SOG_Reports", "SOG_SSRSReport", "SOG_FreeTextInvoice");

    public void Dispose() => _packages.Dispose();

    private async Task<ExplorerViewModel> LoadedAsync(string? model = null)
    {
        var explorer = new ExplorerViewModel { PackagesFolder = _packages.Root };
        if (model is not null) explorer.SelectedModel = model;
        await explorer.LoadAsync();
        return explorer;
    }

    [Fact]
    public async Task Load_lists_models_after_the_all_entry_and_every_report()
    {
        ExplorerViewModel explorer = await LoadedAsync();

        Assert.Equal([ExplorerViewModel.AllModels, "Foundation", "SOG_Reports"], explorer.Models);
        Assert.Equal(4, explorer.Reports.Count);
        Assert.Contains("4 of 4 reports", explorer.Status);
    }

    [Fact]
    public async Task Model_and_search_filter_the_list()
    {
        ExplorerViewModel explorer = await LoadedAsync();

        explorer.SelectedModel = "SOG_Reports";
        Assert.Equal(2, explorer.Reports.Count);
        Assert.Equal("SOG_Reports", explorer.ModelFilter);

        explorer.SearchText = "free";
        Assert.Equal("SOG_FreeTextInvoice", Assert.Single(explorer.Reports).Name);

        explorer.SelectedModel = ExplorerViewModel.AllModels;
        Assert.Null(explorer.ModelFilter);
        Assert.Single(explorer.Reports);
    }

    [Fact]
    public async Task Saved_model_filter_is_kept_when_the_model_still_has_reports()
    {
        ExplorerViewModel explorer = await LoadedAsync(model: "sog_reports");

        Assert.Equal("SOG_Reports", explorer.SelectedModel);
        Assert.Equal(2, explorer.Reports.Count);
    }

    [Fact]
    public async Task Saved_model_filter_that_is_gone_falls_back_to_all()
    {
        ExplorerViewModel explorer = await LoadedAsync(model: "RemovedModel");

        Assert.Equal(ExplorerViewModel.AllModels, explorer.SelectedModel);
        Assert.Equal(4, explorer.Reports.Count);
    }

    [Fact]
    public async Task Selection_survives_a_filter_that_keeps_it_and_clears_otherwise()
    {
        ExplorerViewModel explorer = await LoadedAsync();
        explorer.SelectedReport = explorer.Reports.Single(r => r.Name == "SalesInvoice");

        explorer.SearchText = "Sales";
        Assert.Equal("SalesInvoice", explorer.SelectedReport?.Name);

        explorer.SearchText = "SOG";
        Assert.Null(explorer.SelectedReport);
    }

    [Fact]
    public async Task Folder_that_is_not_a_packages_folder_says_so()
    {
        string notPackages = Path.Combine(_packages.Root, "SOG", "SOG_Reports");
        var explorer = new ExplorerViewModel { PackagesFolder = notPackages };

        await explorer.LoadAsync();

        Assert.Empty(explorer.Reports);
        Assert.Contains("Not a packages folder", explorer.Status);
    }

    [Fact]
    public async Task Catalog_failure_is_reported_not_thrown()
    {
        var explorer = new ExplorerViewModel(_ => throw new UnauthorizedAccessException("denied")) { PackagesFolder = _packages.Root };

        await explorer.LoadAsync();

        Assert.Empty(explorer.Reports);
        Assert.Contains("denied", explorer.Status);
        Assert.False(explorer.IsLoading);
    }
}
