using D365KnowledgeBase.Reports;
using D365SSRSTool.Contracts;
using D365SSRSTool.Core.Catalog;
using D365SSRSTool.Core.Design;
using D365SSRSTool.Core.Preview;
using D365SSRSTool.Core.ViewModels;

namespace D365SSRSTool.Tests;

/// <summary>
/// A report parameter's properties from the report data: the dialog asks only for what changed, the engine writes it,
/// the report is read again with the parameter selected; a report that cannot be saved is not written.
/// </summary>
public sealed class DesignParameterTests : IDisposable
{
    private readonly FakePackagesFolder _folder = new();
    private readonly List<ParameterRequest> _requests = [];
    private string _path = string.Empty;

    private static readonly string Rdl = TestRdl.Report2016(TestRdl.DataSet("Lines", "Id"), TestRdl.Textbox("Title", "=Parameters!ShowTotals.Value", "3in", "0in", "2in", "0.3in"));

    public void Dispose() => _folder.Dispose();

    private static string File(string prompt) =>
        TestRdl.AxReportWith("Invoice", TestRdl.AxDataSet("Lines", "Id"),
                             TestRdl.AxParameter("ShowTotals", "System.Boolean").Replace("@SYS2", prompt) + TestRdl.AxParameter("AX_PartitionKey", hidden: true),
                             ("Report", Rdl), ("ReportCopy", Rdl));

    /// <summary>What the stand-in engine answers; by default written, as the engine would write it.</summary>
    private Func<ParameterRequest, ParameterResponse> Answer { get; set; } = request => new ParameterResponse
    {
        Succeeded = true,
        Saved = true,
        Changes = [new RestoreChange { Area = RestoreChange.ReportParameterArea, Name = request.Parameter, Change = RestoreChange.Changed, Details = "PromptString: @SYS2 -> @SYS1" }],
    };

    private async Task<DesignViewModel> OpenAsync(bool customizable = true)
    {
        _folder.AddModel("Pkg", "Model", customizable);
        _path = _folder.WriteReport("Pkg", "Model", "Invoice", File("@SYS2"));
        var design = new DesignViewModel(new LabelTextService((_, _) => _ => null))
        {
            PackagesFolder = _folder.Root,
            ValidateRdl = (_, _) => Task.FromResult(new ValidateResponse { Schema = RdlNamespaces.Rdl2016 }),
            EditReportParameter = (request, _, _) =>
            {
                _requests.Add(request);
                ParameterResponse response = Answer(request);
                if (response.Saved) System.IO.File.WriteAllText(request.ReportFile, File("@SYS1"));
                return Task.FromResult(response);
            },
        };
        await design.OpenAsync(new ReportEntry("Invoice", "Model", "Pkg", _path));
        return design;
    }

    [Fact]
    public void The_dialog_asks_only_for_what_changed()
    {
        var read = new AxReportParameterEntry("P", null, "System.DateTime", "@SYS2", "Hidden", true, false, false, "=Today", null, null);
        var parameter = new ReportParameterViewModel(read, saveBlocker: null);
        Assert.False(parameter.HasChanges);
        Assert.Equal(ParameterDefaultKind.Value, parameter.DefaultKind);

        parameter.PromptString = " @SYS1 ";
        parameter.Nullable = true;
        parameter.IsNoDefault = true;
        ParameterRequest request = parameter.ToRequest();

        Assert.Equal(("P", "@SYS1", (string?)null, (bool?)null, (bool?)true, (bool?)null, ""),
                     (request.Parameter, request.PromptString, request.UserVisibility, request.AllowBlank, request.Nullable, request.MultiValue, request.DefaultValue));
        Assert.True(parameter.CanWrite);

        parameter.PromptString = "@SYS2";
        parameter.Nullable = false;
        parameter.IsValueDefault = true;                                         // back as read: nothing to write
        Assert.False(parameter.HasChanges);
    }

    [Fact]
    public void A_dataset_default_is_kept_unless_replaced()
    {
        var read = new AxReportParameterEntry("Year", null, null, null, null, false, false, false, null, "GetDefaultYear", "StartDate");
        var parameter = new ReportParameterViewModel(read, saveBlocker: "not a model you can change");

        Assert.True(parameter.IsDataSetDefault);
        Assert.Equal("GetDefaultYear!StartDate", parameter.DataSetDefault);
        Assert.Null(parameter.ToRequest().DefaultValue);

        parameter.IsValueDefault = true;
        Assert.Equal(string.Empty, parameter.ToRequest().DefaultValue);           // an empty value: no default
        parameter.DefaultValue = "=Year(Today)";
        Assert.Equal("=Year(Today)", parameter.ToRequest().DefaultValue);
        Assert.True(parameter.HasChanges);
        Assert.False(parameter.CanWrite);                                        // the report cannot be written
    }

    [Fact]
    public async Task A_change_is_written_and_the_report_read_again()
    {
        DesignViewModel design = await OpenAsync();
        design.SelectedDesign = design.Designs.Single(d => d.Name == "ReportCopy");
        ReportParameterViewModel parameter = design.ParameterProperties("showtotals")!;
        Assert.Equal(("ShowTotals", "@SYS2", "Visible"), (parameter.Name, parameter.PromptString, parameter.UserVisibility));
        parameter.PromptString = "@SYS1";

        Assert.True(await design.SaveParameterAsync(parameter.ToRequest()));

        ParameterRequest sent = _requests.Single();
        Assert.Equal(("Invoice", _path, "ShowTotals", "@SYS1", true), (sent.Report, sent.ReportFile, sent.Parameter, sent.PromptString, sent.Save));
        Assert.Equal("@SYS1", design.ParameterProperties("ShowTotals")!.PromptString);   // read again
        Assert.Equal("ShowTotals", design.SelectedData?.Name);
        Assert.Equal("ReportCopy", design.SelectedDesign?.Name);
        Assert.Equal("Changed the parameter ShowTotals of Invoice (PromptString: @SYS2 -> @SYS1), written into Invoice.xml.", design.Status);
    }

    [Fact]
    public async Task Edits_are_saved_before_the_parameter_is_written()
    {
        DesignViewModel design = await OpenAsync();
        design.SelectedItem = design.Document!.FindItem("Title");
        Assert.Null(design.EditProperty(design.Properties.First(p => p.Name.Trim() == "Top"), "1in"));
        bool savedFirst = false;
        Answer = request =>
        {
            savedFirst = AxReportFile.Read(request.ReportFile).Designs.Single(d => d.Name == "Report").Text!.Contains("<Top>1in</Top>");
            return new ParameterResponse { Succeeded = true, Messages = ["Info: ShowTotals already has these values, nothing was written."] };
        };

        Assert.True(await design.SaveParameterAsync(new ParameterRequest { Parameter = "ShowTotals", AllowBlank = true }));

        Assert.True(savedFirst);
        Assert.Equal("ShowTotals already has these values: nothing was written.", design.Status);
    }

    [Fact]
    public async Task A_report_that_cannot_be_saved_is_not_written()
    {
        DesignViewModel design = await OpenAsync(customizable: false);

        Assert.False(await design.SaveParameterAsync(new ParameterRequest { Parameter = "ShowTotals", PromptString = "@SYS1" }));

        Assert.Empty(_requests);
        Assert.StartsWith("Not changed: Model is not a model you can change", design.Status);
    }

    [Fact]
    public async Task A_refused_change_says_why()
    {
        DesignViewModel design = await OpenAsync();
        Answer = _ => new ParameterResponse { Succeeded = false, Messages = ["Error: UserVisibility is Visible, Hidden, Internal, not Shown."] };

        Assert.False(await design.SaveParameterAsync(new ParameterRequest { Parameter = "ShowTotals", UserVisibility = "Shown" }));

        Assert.Equal("Not changed: UserVisibility is Visible, Hidden, Internal, not Shown.", design.Status);
        Assert.False(design.IsChangingReport);
    }
}
