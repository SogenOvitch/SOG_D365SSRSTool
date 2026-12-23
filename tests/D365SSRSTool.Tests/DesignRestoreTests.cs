using D365KnowledgeBase.Reports;
using D365SSRSTool.Contracts;
using D365SSRSTool.Core.Catalog;
using D365SSRSTool.Core.Design;
using D365SSRSTool.Core.Preview;
using D365SSRSTool.Core.ViewModels;

namespace D365SSRSTool.Tests;

/// <summary>
/// Dataset Restore from the report data: the changes computed first (nothing written), written when confirmed, then
/// the report read again; edits saved first; a report that cannot be saved shows the changes only.
/// </summary>
public sealed class DesignRestoreTests : IDisposable
{
    private readonly FakePackagesFolder _folder = new();
    private readonly List<RestoreRequest> _requests = [];
    private readonly List<string> _designWhenRestored = [];
    private string _path = string.Empty;

    private static readonly string Rdl = TestRdl.Report2016(TestRdl.DataSet("Lines", "Id"), TestRdl.Textbox("Title", "Title", "3in", "0in", "2in", "0.3in"));
    private static readonly string OtherRdl = TestRdl.Report2016(TestRdl.DataSet("Lines", "Id"), TestRdl.Textbox("Other", "Other", "0in", "0in", "1in", "0.25in"));

    private static readonly List<RestoreChange> Changes =
    [
        new() { Area = RestoreChange.FieldArea, DataSet = "Lines", Name = "Amount", Change = RestoreChange.Added, Details = "System.Decimal, alias LinesTmp.1.Amount" },
        new() { Area = RestoreChange.ReportParameterArea, Name = "Lines_Company", Change = RestoreChange.Added, Details = "System.String" },
    ];

    public void Dispose() => _folder.Dispose();

    private static string File(params string[] fields) =>
        TestRdl.AxReportWith("Invoice", TestRdl.AxDataSet("Lines", fields), string.Empty, ("Report", Rdl), ("ReportCopy", OtherRdl));

    /// <summary>What the stand-in engine answers; by default the changes above, written as the engine would.</summary>
    private Func<RestoreRequest, RestoreResponse> Answer { get; set; } = request => new RestoreResponse
    {
        Succeeded = true,
        Saved = request.Save,
        DataSets = request.DataSets ?? ["Lines"],
        Changes = Changes,
        Milliseconds = 5_200,
    };

    private async Task<DesignViewModel> OpenAsync(bool customizable = true)
    {
        _folder.AddModel("Pkg", "Model", customizable);
        _path = _folder.WriteReport("Pkg", "Model", "Invoice", File("Id"));
        var report = new ReportEntry("Invoice", "Model", "Pkg", _path);
        var design = new DesignViewModel(new LabelTextService((_, _) => _ => null))
        {
            PackagesFolder = _folder.Root,
            ValidateRdl = (_, _) => Task.FromResult(new ValidateResponse { Schema = RdlNamespaces.Rdl2016 }),
            RestoreDataSets = (request, progress, _) =>
            {
                _requests.Add(request);
                _designWhenRestored.Add(AxReportFile.Read(request.ReportFile).Designs.Single(d => d.Name == "Report").Text!);
                progress?.Report("Restoring the dataset Lines of Invoice from the data provider class, query or enum (a few seconds each)...");
                RestoreResponse response = Answer(request);
                if (response.Saved) System.IO.File.WriteAllText(request.ReportFile, File("Id", "Amount"));   // as the engine writes it
                return Task.FromResult(response);
            },
        };
        await design.OpenAsync(report);
        return design;
    }

    private static List<string> Fields(DesignViewModel design, string dataSet) =>
        design.Data.Single(n => n.Kind == DataNodeKind.Folder && n.DataSet == dataSet).Children.Select(f => f.Name).ToList();

    [Fact]
    public async Task The_changes_come_first_and_are_written_when_confirmed()
    {
        DesignViewModel design = await OpenAsync();
        design.SelectedDesign = design.Designs.Single(d => d.Name == "ReportCopy");
        design.SelectedData = design.Data.Single(n => n.DataSet == "Lines" && n.Kind == DataNodeKind.Folder).Children[0];
        Assert.Equal("Lines", design.SelectedDataSetName);                       // a field's dataset
        string read = System.IO.File.ReadAllText(_path);

        RestoreResponse computed = (await design.ComputeRestoreAsync(design.SelectedDataSetName))!;

        Assert.False(_requests.Single().Save);
        Assert.Equal(["Lines"], _requests.Single().DataSets);
        Assert.Equal(_path, _requests.Single().ReportFile);
        Assert.Equal("Restore of the dataset Lines of Invoice: 1 field added, 1 report parameter added, not written yet.", design.Status);
        Assert.Equal(read, System.IO.File.ReadAllText(_path));
        Assert.True(design.CanChangeReport);

        Assert.True(await design.SaveRestoreAsync(computed));

        Assert.True(_requests[1].Save);
        Assert.Equal(["Lines"], _requests[1].DataSets);
        Assert.Equal(["Id", "Amount"], Fields(design, "Lines"));                 // the report read again
        Assert.Equal("ReportCopy", design.SelectedDesign?.Name);
        Assert.Equal("Restored the dataset Lines of Invoice: 1 field added, 1 report parameter added, written into Invoice.xml.", design.Status);
        Assert.False(design.HasUnsavedChanges);
    }

    [Fact]
    public async Task Edits_are_saved_before_the_restore_reads_the_file()
    {
        DesignViewModel design = await OpenAsync();
        design.SelectedItem = design.Document!.FindItem("Title");
        Assert.Null(design.EditProperty(design.Properties.First(p => p.Name.Trim() == "Top"), "1in"));

        await design.ComputeRestoreAsync(null);

        Assert.Null(_requests.Single().DataSets);                                // every dataset
        Assert.Contains("<Top>1in</Top>", _designWhenRestored.Single());
        Assert.False(design.HasUnsavedChanges);
    }

    [Fact]
    public async Task A_report_that_cannot_be_saved_shows_the_changes_and_writes_nothing()
    {
        DesignViewModel design = await OpenAsync(customizable: false);

        RestoreResponse computed = (await design.ComputeRestoreAsync("Lines"))!;
        Assert.Equal(2, computed.Changes.Count);

        Assert.False(await design.SaveRestoreAsync(computed));

        Assert.Single(_requests);                                                // no request to write
        Assert.StartsWith("Not restored: Model is not a model you can change", design.Status);
        Assert.Equal(["Id"], Fields(design, "Lines"));
    }

    [Fact]
    public async Task A_refused_restore_says_why()
    {
        DesignViewModel design = await OpenAsync();
        Answer = _ => new RestoreResponse { Succeeded = false, Messages = ["Error: Invoice.xml changed since the restore was computed (saved meanwhile?): restore again."] };

        RestoreResponse computed = (await design.ComputeRestoreAsync("Lines"))!;

        Assert.False(computed.Succeeded);
        Assert.Equal("Not restored: Invoice.xml changed since the restore was computed (saved meanwhile?): restore again.", design.Status);
    }

    [Fact]
    public async Task A_restore_that_changes_nothing_says_so()
    {
        DesignViewModel design = await OpenAsync();
        Answer = request => new RestoreResponse { Succeeded = true, DataSets = ["Lines"] };

        await design.ComputeRestoreAsync("Lines");

        Assert.Equal("Restore changes nothing in the dataset Lines of Invoice.", design.Status);
    }

    [Fact]
    public async Task An_engine_failure_is_reported()
    {
        DesignViewModel design = await OpenAsync();
        design.RestoreDataSets = (_, _, _) => throw new EngineException("The engine stopped.");

        Assert.Null(await design.ComputeRestoreAsync("Lines"));

        Assert.Equal("Not restored: The engine stopped.", design.Status);
        Assert.False(design.IsChangingReport);
    }

    [Fact]
    public void The_changes_are_counted_by_kind()
    {
        RestoreChange Change(string area, string change) => new() { Area = area, Change = change, Name = "x" };

        string summary = DesignViewModel.Summary([
            Change(RestoreChange.ReportParameterArea, RestoreChange.Added), Change(RestoreChange.FieldArea, RestoreChange.Added),
            Change(RestoreChange.FieldArea, RestoreChange.Added), Change(RestoreChange.FieldArea, RestoreChange.Changed),
            Change(RestoreChange.DataSetParameterArea, RestoreChange.Removed)]);

        Assert.Equal("2 fields added, 1 field changed, 1 dataset parameter removed, 1 report parameter added", summary);
    }
}
