using System.Xml;
using D365KnowledgeBase.Reports;
using D365SSRSTool.Contracts;
using D365SSRSTool.Core.Catalog;
using D365SSRSTool.Core.Design;
using D365SSRSTool.Core.Preview;
using D365SSRSTool.Core.ViewModels;

namespace D365SSRSTool.Tests;

/// <summary>
/// Datasets and parameters added to a report or taken away from it: computed, then written as a Restore is; what a design
/// or a parameter still uses stays. The engine is a stand-in.
/// </summary>
public sealed class DesignDataSetsTests : IDisposable
{
    private readonly FakePackagesFolder _folder = new();
    private readonly List<RestoreRequest> _requests = [];
    private readonly List<ParameterRequest> _parameters = [];
    private string _path = string.Empty;

    // Lines is read by a table, Header by an expression that names it, Spare by nothing; AsOf by the other design.
    private static readonly string Rdl = TestRdl.Report2016(TestRdl.DataSet("Lines", "Id"),
        TestRdl.Tablix("Table", "Lines", "=Fields!Id.Value", "b") + TestRdl.Textbox("Title", "=First(Fields!Name.Value, \"Header\")", "0in", "0in", "2in", "0.3in"));
    private static readonly string OtherRdl = TestRdl.Report2016(string.Empty, TestRdl.Textbox("Other", "=Parameters!AsOf.Value", "0in", "0in", "1in", "0.25in"));

    public void Dispose() => _folder.Dispose();

    private async Task<DesignViewModel> OpenAsync()
    {
        _folder.AddModel("Pkg", "Model", true);
        _path = _folder.WriteReport("Pkg", "Model", "Invoice", TestRdl.AxReportWith("Invoice",
            TestRdl.AxDataSet("Lines", "Id") + TestRdl.AxDataSet("Header", "Name") + TestRdl.AxDataSet("Spare", "Id"),
            TestRdl.AxParameter("AsOf") + TestRdl.AxParameter("Unused"), ("Report", Rdl), ("ReportCopy", OtherRdl)));
        var design = new DesignViewModel(new LabelTextService((_, _) => _ => null))
        {
            PackagesFolder = _folder.Root,
            ValidateRdl = (_, _) => Task.FromResult(new ValidateResponse { Schema = RdlNamespaces.Rdl2016 }),
            RestoreDataSets = (request, _, _) =>
            {
                _requests.Add(request);
                return Task.FromResult(new RestoreResponse
                {
                    Succeeded = true, Saved = request.Save, DataSets = request.DataSets ?? [],
                    Changes =
                    [
                        new() { Area = RestoreChange.DataSetArea, Name = request.DataSets![0], Change = request.Add is null ? RestoreChange.Removed : RestoreChange.Added },
                        new() { Area = RestoreChange.ReportParameterArea, Name = "P", Change = request.Add is null ? RestoreChange.Removed : RestoreChange.Added },
                    ],
                });
            },
            EditReportParameter = (request, _, _) =>
            {
                _parameters.Add(request);
                return Task.FromResult(new ParameterResponse { Succeeded = true, Saved = request.Save, Changes = [new() { Area = RestoreChange.ReportParameterArea, Name = request.Parameter, Change = RestoreChange.Changed }] });
            },
        };
        await design.OpenAsync(new ReportEntry("Invoice", "Model", "Pkg", _path));
        return design;
    }

    [Fact]
    public async Task A_dataset_is_added_once_confirmed_by_the_request_it_was_computed_with()
    {
        DesignViewModel design = await OpenAsync();
        NewDataSetViewModel asked = design.CreateNewDataSet();
        asked.Source = "TotalsDP.TotalsTmp";
        Assert.Equal("Totals", asked.Name);                                      // follows what it reads
        Assert.Null(asked.Problem());
        asked.Name = "spare";
        Assert.Equal("The report has a dataset spare already.", asked.Problem());
        asked.Name = "Totals";

        RestoreResponse computed = (await design.ComputeAddDataSetAsync(asked.ToDataSet()))!;

        Assert.Equal("Addition of the dataset Totals of Invoice: 1 dataset added, 1 report parameter added, not written yet.", design.Status);
        Assert.True(await design.SaveRestoreAsync(computed));
        Assert.Equal([false, true], _requests.Select(r => r.Save));
        Assert.All(_requests, r => Assert.Equal(("Totals", NewDataSet.DataProvider, "TotalsDP.TotalsTmp", false), (r.Add!.Name, r.Add.SourceType, r.Add.Source, r.Add.DynamicFilters)));
        Assert.StartsWith("Added the dataset Totals of Invoice: 1 dataset added", design.Status);

        await design.SaveRestoreAsync((await design.ComputeRestoreAsync("Spare"))!);   // a restore after it is only that
        Assert.Null(_requests[^1].Add);
        Assert.StartsWith("Restored the dataset Spare", design.Status);
    }

    [Fact]
    public async Task A_dataset_something_reads_stays_and_another_goes()
    {
        DesignViewModel design = await OpenAsync();

        Assert.Equal("the design Report uses the dataset Lines.", design.WhyDataSetStays("Lines"));
        Assert.Equal("the design Report uses the dataset Header.", design.WhyDataSetStays("Header"));
        Assert.Null(await design.ComputeRemoveDataSetAsync("Lines"));
        Assert.Equal("Not removed: the design Report uses the dataset Lines.", design.Status);
        Assert.Empty(_requests);

        RestoreResponse computed = (await design.ComputeRemoveDataSetAsync("Spare"))!;
        Assert.True(await design.SaveRestoreAsync(computed));
        Assert.All(_requests, r => Assert.Equal("Spare", r.Remove));
        Assert.StartsWith("Removed the dataset Spare of Invoice: 1 dataset removed, 1 report parameter removed", design.Status);
    }

    [Fact]
    public async Task The_edits_not_saved_yet_count_for_what_is_used()
    {
        DesignViewModel design = await OpenAsync();
        Assert.Null(design.WhyParameterStays("Unused"));
        design.SelectedItem = design.Document!.FindItem("Title");
        design.SelectedSlot = design.ExpressionSlots.First(s => s.Name.StartsWith("Value", StringComparison.Ordinal));
        design.ExpressionDraft = "=Parameters!Unused.Value";
        Assert.Null(design.ApplyExpressionDraft());

        Assert.Equal("the design Report uses the parameter Unused.", design.WhyParameterStays("Unused"));
        Assert.Null(design.WhyDataSetStays("Header"));
    }

    [Fact]
    public async Task A_parameter_is_added_with_its_type_and_removed_when_no_design_reads_it()
    {
        DesignViewModel design = await OpenAsync();
        ReportParameterViewModel parameter = design.CreateNewParameter();
        Assert.True(parameter.IsNew);
        Assert.False(parameter.CanWrite);                                        // no name yet
        Assert.Equal("The report has a parameter asof already.", design.WhyNotParameterName("asof"));
        Assert.StartsWith("Give the parameter a name", design.WhyNotParameterName("As of"));
        parameter.Name = "Until";
        parameter.DataType = "System.DateTime";
        parameter.Nullable = true;
        Assert.Null(design.WhyNotParameterName(parameter.Name));

        Assert.True(await design.SaveParameterAsync(parameter.ToRequest()));
        ParameterRequest added = _parameters.Single();
        Assert.Equal((ParameterRequest.Add, "Until", "System.DateTime", true, true), (added.Action, added.Parameter, added.DataType, added.Nullable, added.Save));
        Assert.StartsWith("Added the parameter Until of Invoice", design.Status);

        Assert.False(await design.RemoveParameterAsync("AsOf"));                 // the design not shown reads it
        Assert.Equal("Not removed: the design ReportCopy uses the parameter AsOf.", design.Status);
        Assert.True(await design.RemoveParameterAsync("Unused"));
        Assert.Equal((ParameterRequest.Remove, "Unused"), (_parameters[^1].Action, _parameters[^1].Parameter));
    }

    [Theory]
    [InlineData("=Sum(Fields!Id.Value)", "Lines", true, true)]                   // the only dataset: any field is its own
    [InlineData("=Sum(Fields!Id.Value)", "Lines", false, false)]
    [InlineData("=CountRows(\"lines\")", "Lines", false, true)]
    [InlineData("Fields!Id.Value", "Lines", true, false)]                        // a text, not an expression
    public void A_field_or_a_scope_reads_a_dataset(string value, string dataSet, bool only, bool used)
    {
        var xml = new XmlDocument();
        xml.LoadXml(TestRdl.Report2016(TestRdl.DataSet("Lines", "Id"), TestRdl.Textbox("T", value)));

        Assert.Equal(used, DataUses.UsesDataSet(xml, dataSet, only));            // the design's own copy of Lines does not count
    }

    [Fact]
    public async Task What_can_be_read_is_listed_for_the_last_text_typed()
    {
        var answers = new Dictionary<string, TaskCompletionSource<SourcesResponse>> { ["Sa"] = new(), ["Sales"] = new() };
        var dataSet = new NewDataSetViewModel((request, _) => answers[request.Text].Task);
        dataSet.Source = "Sa";
        Task first = dataSet.SearchAsync();
        dataSet.Source = "Sales";
        Task second = dataSet.SearchAsync();

        answers["Sales"].SetResult(new SourcesResponse { Sources = ["SalesDP.SalesTmp", "SalesDP.TaxTmp"], More = true });
        await second;
        answers["Sa"].SetResult(new SourcesResponse { Sources = ["SafetyDP.SafetyTmp"] });
        await first;

        Assert.Equal(["SalesDP.SalesTmp", "SalesDP.TaxTmp"], dataSet.Sources);
        Assert.Equal("The first 2: type more of the name.", dataSet.SearchNote);
        Assert.Equal(string.Empty, dataSet.Name);                                // no table yet
        Assert.StartsWith("A data provider class is given with its table", dataSet.Problem());

        dataSet.DynamicFilters = true;
        dataSet.Kind = DataSetKind.All.Single(k => k.SourceType == NewDataSet.Enum);
        Assert.Empty(dataSet.Sources);
        Assert.Equal(string.Empty, dataSet.Source);
        dataSet.Source = "NoYes";
        Assert.Equal(("NoYes", false), (dataSet.ToDataSet().Name, dataSet.ToDataSet().DynamicFilters));   // an enum has nothing to filter
    }
}
