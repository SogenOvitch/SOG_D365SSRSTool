using D365KnowledgeBase.Reports;
using D365SSRSTool.Contracts;
using D365SSRSTool.Core.Catalog;
using D365SSRSTool.Core.Design;
using D365SSRSTool.Core.Preview;
using D365SSRSTool.Core.ViewModels;

namespace D365SSRSTool.Tests;

/// <summary>Deploy from the design pane: the report as saved, edits saved first, the outcome in the status bar.</summary>
public sealed class DesignDeployTests : IDisposable
{
    private readonly FakePackagesFolder _folder = new();
    private readonly List<DeployRequest> _requests = [];
    private readonly List<string> _savedWhenDeployed = [];

    private static readonly string Rdl = TestRdl.Report2016(TestRdl.DataSet("Lines", "Id"), TestRdl.Textbox("Title", "Title", "3in", "0in", "2in", "0.3in"));
    private static readonly string OtherRdl = TestRdl.Report2016(TestRdl.DataSet("Lines", "Id"), TestRdl.Textbox("Other", "Other", "0in", "0in", "1in", "0.25in"));

    public void Dispose() => _folder.Dispose();

    /// <summary>What the stand-in engine answers; a success by default.</summary>
    private Func<DeployResponse> Answer { get; set; } = () => new DeployResponse
    {
        Succeeded = true,
        Server = "http://127.0.0.1:80/ReportServer",
        Module = "Pkg",
        Designs = ["Report", "ReportCopy"],
        Messages = ["Info: Invoice.Report, Pkg has been deployed"],
        Milliseconds = 19_400,
    };

    /// <summary>Schema errors the save's check finds, by a text the RDL holds.</summary>
    private string? SchemaError { get; set; }

    private async Task<(DesignViewModel Design, ReportEntry Report)> OpenAsync(bool customizable = true)
    {
        _folder.AddModel("Pkg", "Model", customizable);
        string path = _folder.WriteReport("Pkg", "Model", "Invoice", TestRdl.AxReport("Invoice", ("Report", Rdl), ("ReportCopy", OtherRdl)));
        var report = new ReportEntry("Invoice", "Model", "Pkg", path);
        var design = new DesignViewModel(new LabelTextService((_, _) => _ => null))
        {
            PackagesFolder = _folder.Root,
            ValidateRdl = (rdl, _) =>
            {
                var response = new ValidateResponse { Schema = RdlNamespaces.Rdl2016 };
                if (SchemaError is { } error && rdl.Contains(error, StringComparison.Ordinal)) response.Errors.Add($"(line 1, 1) {error} is not valid");
                return Task.FromResult(response);
            },
            DeployReport = (request, progress, _) =>
            {
                _requests.Add(request);
                _savedWhenDeployed.Add(AxReportFile.Read(request.ReportFile).Designs.Single(d => d.Name == "Report").Text!);
                progress?.Report("Generating the server RDL of Invoice (the build's report step)...");
                return Task.FromResult(Answer());
            },
        };
        await design.OpenAsync(report);
        return (design, report);
    }

    private static void MoveTitle(DesignViewModel design, string top)
    {
        design.SelectedItem = design.Document!.FindItem("Title");
        Assert.Null(design.EditProperty(design.Properties.First(p => p.Name.Trim() == "Top"), top));
    }

    [Fact]
    public async Task The_question_names_every_design_it_replaces()
    {
        (DesignViewModel design, _) = await OpenAsync();

        string question = design.DeployQuestion()!;

        Assert.StartsWith("Deploy Invoice to the local report server?", question);
        Assert.Contains("Each of its 2 designs (Report, ReportCopy) replaces the one deployed as /Dynamics/Invoice.<design>", question);
        Assert.DoesNotContain("edits", question);
        Assert.True(design.CanDeploy);
    }

    [Fact]
    public async Task Edits_are_saved_first_then_the_report_file_is_deployed()
    {
        (DesignViewModel design, ReportEntry report) = await OpenAsync();
        MoveTitle(design, "1.5in");
        Assert.Contains("The edits of Report are saved into the AxReport file first", design.DeployQuestion());

        DeployResponse? response = await design.DeployAsync();

        Assert.True(response?.Succeeded, design.Status);
        Assert.False(design.HasUnsavedChanges);
        DeployRequest request = Assert.Single(_requests);
        Assert.Equal("Invoice", request.Report);
        Assert.Equal(report.FilePath, request.ReportFile);
        Assert.Contains("<Top>1.5in</Top>", _savedWhenDeployed.Single());       // on disk before the engine read it
        Assert.Equal("Deployed Invoice (Report, ReportCopy) to http://127.0.0.1:80/ReportServer in 19.4 s.", design.Status);
        Assert.False(design.IsDeploying);
        Assert.True(design.CanDeploy);
    }

    [Fact]
    public async Task A_save_refused_deploys_nothing()
    {
        (DesignViewModel design, ReportEntry report) = await OpenAsync();
        string before = File.ReadAllText(report.FilePath);
        SchemaError = "1.5in";
        MoveTitle(design, "1.5in");

        Assert.Null(await design.DeployAsync());

        Assert.Empty(_requests);
        Assert.Equal(before, File.ReadAllText(report.FilePath));
        Assert.StartsWith("Not deployed: the edits could not be saved: the edits break the RDL schema", design.Status);
        Assert.True(design.HasUnsavedChanges);
    }

    [Fact]
    public async Task A_report_that_cannot_be_saved_deploys_as_saved_without_the_edits()
    {
        (DesignViewModel design, ReportEntry report) = await OpenAsync(customizable: false);
        string before = File.ReadAllText(report.FilePath);
        MoveTitle(design, "1.5in");
        Assert.Contains("The edits are not deployed", design.DeployQuestion());

        Assert.True((await design.DeployAsync())?.Succeeded);

        Assert.Equal(before, File.ReadAllText(report.FilePath));
        Assert.DoesNotContain("<Top>1.5in</Top>", _savedWhenDeployed.Single());
        Assert.True(design.HasUnsavedChanges);                                  // still there to preview
    }

    [Fact]
    public async Task A_failed_deployment_shows_its_first_error()
    {
        (DesignViewModel design, _) = await OpenAsync();
        Answer = () => new DeployResponse
        {
            Server = "http://127.0.0.1:80/ReportServer",
            Messages = ["Error: The request failed with HTTP status 401: Unauthorized.", "Info: nothing deployed"],
        };

        DeployResponse? response = await design.DeployAsync();

        Assert.False(response?.Succeeded);
        Assert.Equal("Not deployed: The request failed with HTTP status 401: Unauthorized.", design.Status);
    }

    [Fact]
    public async Task An_engine_that_fails_is_said_and_the_pane_is_ready_again()
    {
        (DesignViewModel design, _) = await OpenAsync();
        design.DeployReport = (_, _, _) => throw new EngineException("The engine did not start within 120 s.");

        Assert.Null(await design.DeployAsync());

        Assert.Equal("Not deployed: The engine did not start within 120 s.", design.Status);
        Assert.False(design.IsDeploying);
        Assert.True(design.CanDeploy);
    }
}
