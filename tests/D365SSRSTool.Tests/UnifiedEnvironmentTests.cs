using D365KnowledgeBase.Devbox;
using D365SSRSTool.Core.Catalog;
using D365SSRSTool.Core.Design;
using D365SSRSTool.Core.ViewModels;

namespace D365SSRSTool.Tests;

/// <summary>
/// A unified developer environment: the developer's models and Microsoft's packages in two folders, used when it is
/// chosen or when there is no development box.
/// </summary>
public sealed class UnifiedEnvironmentTests : IDisposable
{
    private readonly FakePackagesFolder _box = new FakePackagesFolder().AddModel("ApplicationSuite", "Foundation", "BoxReport");
    private readonly FakePackagesFolder _own = new FakePackagesFolder().AddModel("Contoso", "ContosoReports", "ContosoInvoice");
    private readonly FakePackagesFolder _microsoft = new FakePackagesFolder().AddModel("ApplicationSuite", "Foundation", false, "SalesInvoice", "CustAccountStatement");
    private readonly string _work = Path.Combine(Path.GetTempPath(), "D365SSRSTool.Tests", Guid.NewGuid().ToString("N"));
    private int _unifiedAsked;

    public UnifiedEnvironmentTests()
    {
        Directory.CreateDirectory(_work);
        Directory.CreateDirectory(Path.Combine(_microsoft.Root, "bin"));
        File.WriteAllText(Path.Combine(_microsoft.Root, "bin", "xppc.exe"), string.Empty);
    }

    private string Links => Path.Combine(_work, "links");

    public void Dispose()
    {
        if (Directory.Exists(Links))
            foreach (string merged in Directory.GetDirectories(Links)) MergedPackagesFolder.Delete(merged);
        Directory.Delete(_work, recursive: true);
        _box.Dispose();
        _own.Dispose();
        _microsoft.Dispose();
    }

    private string WriteConfiguration(int host = 4, string? microsoft = null)
    {
        string file = Path.Combine(_work, "xppconfig.json");
        File.WriteAllText(file, $$"""
            { "BusinessDatabasePassword": "x", "CloudInstanceURL": "https:\/\/contoso.example\/", "ModelStoreFolder": {{Json(_own.Root)}},
              "ReferencePackagesPaths": [ {{Json(microsoft ?? _microsoft.Root)}} ], "RuntimeHostType": {{host}}, "ModuleExclusionList": null }
            """);
        return file;

        static string Json(string text) => System.Text.Json.JsonSerializer.Serialize(text);
    }

    private ExplorerViewModel Explorer(bool box, bool unified) => new()
    {
        Locator = new MetadataLocator
        {
            DetectDevelopmentBox = () => box ? _box.Root : null,
            DetectUnified = () => { _unifiedAsked++; return unified ? UnifiedEnvironment.Read(WriteConfiguration()) : null; },
            LinksFolder = Links,
        },
    };

    [Fact]
    public async Task Automatic_takes_the_development_box_and_does_not_look_further()
    {
        ExplorerViewModel explorer = Explorer(box: true, unified: true);

        await explorer.LoadAsync();

        Assert.False(explorer.IsUnified);
        Assert.Equal(_box.Root, explorer.PackagesFolder);
        Assert.Equal(_box.Root, explorer.MetadataFolder);
        Assert.Equal("BoxReport", Assert.Single(explorer.Reports).Name);
        Assert.Equal(0, _unifiedAsked);
        Assert.False(Directory.Exists(Links));
    }

    [Fact]
    public async Task Automatic_falls_back_to_the_unified_environment_when_there_is_no_box()
    {
        ExplorerViewModel explorer = Explorer(box: false, unified: true);

        await explorer.LoadAsync();

        Assert.True(explorer.IsUnified);
        Assert.Equal(MetadataSource.Automatic, explorer.Source);
        Assert.Equal(["ContosoInvoice", "CustAccountStatement", "SalesInvoice"], explorer.Reports.Select(r => r.Name));
        Assert.Equal(_own.Root, explorer.OwnModelsFolder);
        Assert.Equal(string.Empty, explorer.PackagesFolder);          // the box is looked for first at the next start too
        Assert.Equal((string.Empty, string.Empty), (explorer.OwnModelsFolderSetting, explorer.ReferenceFoldersSetting));
    }

    [Fact]
    public async Task A_wrong_packages_folder_is_reported_not_replaced()
    {
        ExplorerViewModel explorer = Explorer(box: false, unified: true);
        explorer.PackagesFolder = _work;

        await explorer.LoadAsync();

        Assert.False(explorer.IsUnified);
        Assert.Contains("Not a packages folder", explorer.Status);
        Assert.Equal(0, _unifiedAsked);
    }

    [Fact]
    public async Task Nothing_found_says_the_same_as_before()
    {
        ExplorerViewModel explorer = Explorer(box: false, unified: false);

        await explorer.LoadAsync();

        Assert.False(explorer.IsUnified);
        Assert.Equal("No PackagesLocalDirectory found: choose one.", explorer.Status);
    }

    [Fact]
    public async Task Chosen_the_unified_environment_wins_over_the_box_and_the_box_comes_back()
    {
        ExplorerViewModel explorer = Explorer(box: true, unified: true);
        await explorer.LoadAsync();

        explorer.Source = MetadataSource.Unified;
        await explorer.LoadAsync();
        Assert.Equal(3, explorer.Reports.Count);
        Assert.NotEqual(_box.Root, explorer.MetadataFolder);

        explorer.Source = MetadataSource.DevelopmentBox;
        await explorer.LoadAsync();
        Assert.Equal(_box.Root, explorer.MetadataFolder);
        Assert.Equal("BoxReport", Assert.Single(explorer.Reports).Name);
    }

    [Fact]
    public async Task The_box_alone_never_uses_the_unified_environment()
    {
        ExplorerViewModel explorer = Explorer(box: false, unified: true);
        explorer.Source = MetadataSource.DevelopmentBox;

        await explorer.LoadAsync();

        Assert.False(explorer.IsUnified);
        Assert.Equal(0, _unifiedAsked);
    }

    [Fact]
    public async Task Folders_can_be_given_without_a_configuration_and_are_saved()
    {
        ExplorerViewModel explorer = Explorer(box: false, unified: false);
        explorer.Source = MetadataSource.Unified;
        await explorer.LoadAsync();
        Assert.Contains("No unified environment is configured", explorer.Status);

        explorer.OwnModelsFolder = _own.Root;
        explorer.ReferenceFolders = _microsoft.Root + "; ";
        await explorer.LoadAsync();

        Assert.Equal(3, explorer.Reports.Count);
        Assert.Equal(_own.Root, explorer.OwnModelsFolderSetting);

        explorer.ReferenceFolders = Path.Combine(_work, "gone");
        await explorer.LoadAsync();
        Assert.Contains("Folder not found", explorer.Status);
        Assert.Empty(explorer.Reports);
    }

    [Fact]
    public async Task Labels_of_both_folders_are_read_and_the_design_pane_follows()
    {
        _own.WriteLabelFile("Contoso", "ContosoReports", "Contoso_en-US", "Contoso", null, "Title=Contoso invoice");
        _microsoft.WriteLabelFile("ApplicationSuite", "Foundation", "Sales_en-US", "Sales", null, "Total=Total amount");
        using var main = new MainViewModel(Explorer(box: false, unified: true));

        await main.Explorer.LoadAsync();

        Assert.Equal(main.Explorer.MetadataFolder, main.Design.PackagesFolder);
        IReadOnlyDictionary<string, string?> texts = await new LabelTextService().ReadAsync(main.Design.PackagesFolder, "en-US", ["@Contoso:Title", "@Sales:Total"]);
        Assert.Equal(["Contoso invoice", "Total amount"], texts.Values);
    }

    [Fact]
    public async Task Deploy_is_offered_on_a_box_and_not_on_a_unified_environment()
    {
        using var main = new MainViewModel(Explorer(box: true, unified: true));
        await main.Explorer.LoadAsync();
        main.Explorer.SelectedReport = main.Explorer.Reports[0];
        await main.OpenTask;
        Assert.True(main.Design.CanDeploy);

        main.Explorer.Source = MetadataSource.Unified;
        await main.Explorer.LoadAsync();
        main.Explorer.SelectedReport = main.Explorer.Reports[0];
        await main.OpenTask;
        Assert.False(main.Design.HasReportServer);
        Assert.False(main.Design.CanDeploy);

        main.Explorer.Source = MetadataSource.Automatic;
        await main.Explorer.LoadAsync();
        main.Explorer.SelectedReport = main.Explorer.Reports[0];
        await main.OpenTask;
        Assert.True(main.Design.CanDeploy);
    }

    [Fact]
    public void Writing_through_the_links_writes_the_developers_file()
    {
        string merged = new MetadataLocator { LinksFolder = Links }.Merge([_own.Root, _microsoft.Root]);
        string through = Path.Combine(merged, "Contoso", "ContosoReports", "AxReport", "ContosoInvoice.xml");

        string next = through + ".tmp";
        File.WriteAllText(next, "changed");
        File.Replace(next, through, null);

        Assert.Equal("changed", File.ReadAllText(Path.Combine(_own.Root, "Contoso", "ContosoReports", "AxReport", "ContosoInvoice.xml")));
    }

    [Fact]
    public void Configuration_of_another_kind_or_unreadable_is_not_a_unified_environment()
    {
        Assert.True(UnifiedEnvironment.Read(WriteConfiguration())!.IsCloudRuntime);
        Assert.False(UnifiedEnvironment.Read(WriteConfiguration(host: 0))!.IsCloudRuntime);

        string broken = Path.Combine(_work, "broken.json");
        File.WriteAllText(broken, "{ not json");
        Assert.Null(UnifiedEnvironment.Read(broken));
        Assert.Null(UnifiedEnvironment.Read(Path.Combine(_work, "missing.json")));
    }
}

/// <summary>The folder of links itself: brought up to date, a package in both folders, and never a file lost.</summary>
public sealed class MergedPackagesFolderTests : IDisposable
{
    private readonly FakePackagesFolder _own = new FakePackagesFolder().AddModel("Contoso", "ContosoReports", "ContosoInvoice").AddModel("Shared", "SharedOwn", "OwnReport");
    private readonly FakePackagesFolder _microsoft = new FakePackagesFolder().AddModel("ApplicationSuite", "Foundation", "SalesInvoice").AddModel("Shared", "SharedMicrosoft", "MicrosoftReport");
    private readonly string _merged = Path.Combine(Path.GetTempPath(), "D365SSRSTool.Tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_merged) && MergedPackagesFolder.IsMerged(_merged)) MergedPackagesFolder.Delete(_merged);
        else if (Directory.Exists(_merged)) Directory.Delete(_merged, recursive: true);
        _own.Dispose();
        _microsoft.Dispose();
    }

    private void Refresh() => MergedPackagesFolder.Refresh(_merged, [_own.Root, _microsoft.Root]);

    private string[] Reports() => [.. ReportCatalog.Load(_merged).Reports.Select(r => r.Name)];

    private static string[] Files(string folder) => [.. Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Order()];

    [Fact]
    public void A_package_in_both_folders_shows_the_models_of_both()
    {
        Refresh();

        Assert.Equal(["ContosoInvoice", "MicrosoftReport", "OwnReport", "SalesInvoice"], Reports());
        Refresh();                                             // again: the same
        Assert.Equal(4, Reports().Length);
    }

    [Fact]
    public void Packages_added_moved_and_removed_are_followed()
    {
        Refresh();
        _own.AddModel("Fabrikam", "FabrikamReports", "FabrikamOrder").AddModel("ApplicationSuite", "OwnExtension", "Extended");
        Directory.Delete(Path.Combine(_own.Root, "Contoso"), recursive: true);
        Directory.Delete(Path.Combine(_own.Root, "Shared"), recursive: true);

        Refresh();

        Assert.Equal(["Extended", "FabrikamOrder", "MicrosoftReport", "SalesInvoice"], Reports());
    }

    [Fact]
    public void Deleting_it_leaves_the_packages_whole()
    {
        string[] own = Files(_own.Root), microsoft = Files(_microsoft.Root);
        Refresh();

        MergedPackagesFolder.Delete(_merged);

        Assert.False(Directory.Exists(_merged));
        Assert.Equal(own, Files(_own.Root));
        Assert.Equal(microsoft, Files(_microsoft.Root));
    }

    [Fact]
    public void A_folder_of_the_user_is_never_taken_over()
    {
        Directory.CreateDirectory(_merged);
        File.WriteAllText(Path.Combine(_merged, "mine.txt"), "mine");

        Assert.Throws<InvalidOperationException>(Refresh);
        Assert.Throws<InvalidOperationException>(() => MergedPackagesFolder.Delete(_merged));
        Assert.Throws<ArgumentException>(() => MergedPackagesFolder.Refresh(Path.Combine(_own.Root, "links"), [_own.Root]));
        Assert.True(File.Exists(Path.Combine(_merged, "mine.txt")));
    }
}
