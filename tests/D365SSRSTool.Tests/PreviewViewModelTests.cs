using System.Buffers.Binary;
using System.Data;
using D365SSRSTool.Contracts;
using D365SSRSTool.Core.Catalog;
using D365SSRSTool.Core.Design;
using D365SSRSTool.Core.Preview;
using D365SSRSTool.Core.ViewModels;

namespace D365SSRSTool.Tests;

/// <summary>The preview panel against a fake engine: when it renders, what it sends, what it shows.</summary>
public sealed class PreviewViewModelTests : IDisposable
{
    private readonly FakePackagesFolder _folder = new();
    private readonly List<FakeEngine> _engines = [];

    public void Dispose() => _folder.Dispose();

    /// <summary>Answers each preview with one page per <see cref="Pages"/> entry; <see cref="Gate"/> holds the answer back.</summary>
    private sealed class FakeEngine(string pageFolder) : IPreviewEngine
    {
        public List<PreviewRequest> Requests { get; } = [];
        public TaskCompletionSource? Gate { get; set; }
        public string? Error { get; set; }
        public bool Disposed { get; private set; }

        /// <summary>Reported before the answer, as the engine reports its slow steps.</summary>
        public List<string> Steps { get; } = [];

        public async Task<PreviewResponse> PreviewAsync(PreviewRequest request, IProgress<string>? progress = null, CancellationToken cancellationToken = default)
        {
            Requests.Add(request);
            foreach (string step in Steps) progress?.Report(step);
            if (Gate is { } gate) await gate.Task;
            if (Error is not null) throw new EngineException(Error);

            string page = Path.Combine(pageFolder, $"page{Requests.Count:000}.png");
            WritePngHeader(page, 1632, 2112);                    // 8.5 x 11 in at 192 dpi
            return new PreviewResponse
            {
                PageImages = [page],
                PageCount = 1,
                Pdf = Path.Combine(pageFolder, "report.pdf"),
                Parameters =
                [
                    new PreviewParameterInfo { Name = "AX_PartitionKey", DataType = "String", Value = "initial", IsHidden = true },
                    new PreviewParameterInfo { Name = "FromDate", DataType = "DateTime", Value = "2026-01-01", Prompt = "From date" },
                ],
                DataSets =
                [
                    request.DataSets.FirstOrDefault(d => d.Name == "Lines")
                    ?? new DataSetRows("Lines") { Columns = ["Id", "Amount"], Rows = [["Id 1", "1234.5"], ["Id 2", "-12.25"]] },
                ],
                Warnings = ["rsInvalidExpression: textbox9"],
                Notes = ["Unresolved label: @SYS1"],
                RenderMilliseconds = 1200,
            };
        }

        public Task<ValidateResponse> ValidateAsync(string rdl, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ValidateResponse());

        public Task<DeployResponse> DeployAsync(DeployRequest request, IProgress<string>? progress = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(new DeployResponse { Succeeded = true });

        public Task<CreateReportResponse> CreateReportAsync(CreateReportRequest request, IProgress<string>? progress = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(new CreateReportResponse { Succeeded = true });

        public Task<SourcesResponse> FindSourcesAsync(SourcesRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(new SourcesResponse());

        public Task<RestoreResponse> RestoreAsync(RestoreRequest request, IProgress<string>? progress = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(new RestoreResponse { Succeeded = true });

        public Task<ParameterResponse> EditParameterAsync(ParameterRequest request, IProgress<string>? progress = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ParameterResponse { Succeeded = true });

        public void Dispose() => Disposed = true;
    }

    private static void WritePngHeader(string path, int width, int height)
    {
        var bytes = new byte[24];
        new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, (byte)'I', (byte)'H', (byte)'D', (byte)'R' }.CopyTo(bytes, 0);
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(16), width);
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(20), height);
        File.WriteAllBytes(path, bytes);
    }

    private FakeEngine Engine => _engines[^1];

    private (DesignViewModel Design, PreviewViewModel Preview) NewPanel()
    {
        var design = new DesignViewModel(new LabelTextService((_, _) => _ => null)) { PackagesFolder = _folder.Root };
        var preview = new PreviewViewModel(design, packages =>
        {
            var engine = new FakeEngine(_folder.Root);
            _engines.Add(engine);
            return engine;
        }, new PreviewProfileStore(Path.Combine(_folder.Root, "profiles")));
        return (design, preview);
    }

    /// <summary>Random data, chosen as the user does before the preview renders anything.</summary>
    private static void ChooseRandomData(PreviewViewModel preview) => preview.Data.SelectedChoice = preview.Data.Choices[0];

    private ReportEntry Report(string name)
    {
        string rdl = TestRdl.Report2016(TestRdl.DataSet("Lines", "Id"), TestRdl.Textbox("Title", "=Fields!Id.Value"));
        string path = _folder.WriteReport("Pkg", "Model", name, TestRdl.AxReportWith(name,
            TestRdl.AxDataSet("Lines", "Id", "Amount:System.Double", "Total()"), TestRdl.AxParameter("FromDate", "System.DateTime"),
            ("Report", rdl), ("Report_CN", rdl)));
        return new ReportEntry(name, "Model", "Pkg", path);
    }

    [Fact]
    public async Task Nothing_renders_until_the_panel_is_shown_and_the_data_chosen_then_the_design_shown_renders()
    {
        var (design, preview) = NewPanel();
        await design.OpenAsync(Report("Invoice"));
        Assert.Empty(_engines);

        preview.IsVisible = true;                                          // no data chosen: nothing renders yet
        await preview.LastRefresh;
        Assert.Empty(_engines);
        Assert.Equal(PreviewViewModel.ChooseData, preview.Status);

        preview.Data.SelectedChoice = preview.Data.Choices[0];             // random data, chosen
        await preview.LastRefresh;

        PreviewRequest request = Assert.Single(Engine.Requests);
        Assert.Equal(("Invoice", "Report", 3, PreviewViewModel.Dpi), (request.Report, request.Design, request.Rows, request.Dpi));
        Assert.Empty(request.Parameters);

        PreviewPage page = Assert.Single(preview.Pages);
        Assert.Equal((816, 1056), (page.Width, page.Height));             // real size in 1/96 in
        Assert.Equal(["FromDate", "AX_PartitionKey"], preview.Parameters.Select(p => p.Name));
        Assert.Equal("From date", preview.Parameters[0].Title);
        Assert.Equal(["rsInvalidExpression: textbox9", "Unresolved label: @SYS1"], preview.Notes);
        Assert.NotNull(preview.Pdf);
        Assert.False(preview.IsBusy);
        Assert.Contains("Invoice / Report: 1 page(s)", preview.Status);
    }

    [Fact]
    public async Task While_it_renders_the_engines_step_shows_in_the_status_and_the_activities()
    {
        var (design, preview) = NewPanel();
        await design.OpenAsync(Report("Invoice"));
        ChooseRandomData(preview);
        preview.IsVisible = true;
        await preview.LastRefresh;                                         // the engine exists from now on
        Engine.Steps.Add("Reading the label files (de, first preview in this language)...");
        Engine.Gate = new TaskCompletionSource();

        Task render = preview.RefreshAsync();
        // Progress<T> posts the step (to the thread pool here, to the UI in the app).
        for (int i = 0; i < 200 && !preview.Status.Contains("label files"); i++) await Task.Delay(10);

        Assert.Equal("Invoice / Report: Reading the label files (de, first preview in this language)...", preview.Status);
        Assert.True(design.Activities.IsBusy);
        Assert.Equal("Preview of Invoice / Report: Reading the label files (de, first preview in this language)...", design.Activities.Text);

        Engine.Gate.SetResult();
        await render;
        Assert.False(design.Activities.IsBusy);
        Assert.Contains("Invoice / Report: 1 page(s)", preview.Status);
    }

    [Fact]
    public async Task An_edited_value_is_pinned_for_the_report_until_reset()
    {
        var (design, preview) = NewPanel();
        await design.OpenAsync(Report("Invoice"));
        ChooseRandomData(preview);
        preview.IsVisible = true;
        await preview.LastRefresh;

        preview.Parameters[0].Value = "2026-06-30";
        Assert.True(preview.Parameters[0].IsPinned);
        await preview.RefreshAsync();
        Assert.Equal([("FromDate", "2026-06-30")], Engine.Requests[1].Parameters.Select(p => (p.Name, p.Value)));
        Assert.True(preview.Parameters.Single(p => p.Name == "FromDate").IsPinned);
        Assert.False(preview.Parameters.Single(p => p.Name == "AX_PartitionKey").IsPinned);

        design.SelectedDesign = design.Designs[1];                         // renders on its own while shown
        await preview.LastRefresh;
        Assert.Equal("Report_CN", Engine.Requests[2].Design);
        Assert.Single(Engine.Requests[2].Parameters);                      // parameters belong to the report

        preview.Unpin(preview.Parameters[0]);
        await preview.RefreshAsync();
        Assert.Empty(Engine.Requests[3].Parameters);

        preview.Parameters[0].Value = "2026-03-31";
        int renders = Engine.Requests.Count;
        await design.OpenAsync(Report("Statement"));
        await preview.LastRefresh;
        Assert.Equal(renders, Engine.Requests.Count);                      // another report: its data is chosen again
        Assert.Equal(PreviewViewModel.ChooseData, preview.Status);
        Assert.Empty(preview.Pages);

        ChooseRandomData(preview);
        await preview.LastRefresh;
        Assert.Equal(("Statement", "Report"), (Engine.Requests[^1].Report, Engine.Requests[^1].Design));
        Assert.Empty(Engine.Requests[^1].Parameters);
    }

    [Fact]
    public async Task Refreshes_asked_while_one_renders_become_one_more_render()
    {
        var (design, preview) = NewPanel();
        await design.OpenAsync(Report("Invoice"));
        ChooseRandomData(preview);
        preview.IsVisible = true;
        await preview.LastRefresh;

        Engine.Gate = new TaskCompletionSource();
        Task running = preview.RefreshAsync();
        Assert.True(preview.IsBusy);
        preview.Data.Rows = 7;
        _ = preview.RefreshAsync();
        _ = preview.RefreshAsync();
        Engine.Gate.SetResult();
        await running;

        Assert.Equal(3, Engine.Requests.Count);
        Assert.Equal(7, Engine.Requests[^1].Rows);
        Assert.False(preview.IsBusy);
    }

    [Fact]
    public async Task An_engine_failure_is_the_status_and_a_new_packages_folder_gets_a_new_engine()
    {
        var (design, preview) = NewPanel();
        await design.OpenAsync(Report("Invoice"));
        ChooseRandomData(preview);
        preview.IsVisible = true;
        await preview.LastRefresh;
        FakeEngine first = Engine;

        first.Error = "The engine stopped.";
        await preview.RefreshAsync();
        Assert.Equal("The engine stopped.", preview.Status);
        Assert.False(preview.IsBusy);

        design.PackagesFolder = Path.Combine(_folder.Root, "Other");
        await preview.RefreshAsync();
        Assert.True(first.Disposed);
        Assert.Equal(2, _engines.Count);

        preview.Dispose();
        Assert.True(Engine.Disposed);
    }

    [Fact]
    public async Task A_report_without_a_precision_design_clears_the_panel()
    {
        var (design, preview) = NewPanel();
        await design.OpenAsync(Report("Invoice"));
        ChooseRandomData(preview);
        preview.IsVisible = true;
        await preview.LastRefresh;

        string path = _folder.WriteReport("Pkg", "Model", "Auto", TestRdl.AxReport("Auto", ("AutoDesign", null)));
        await design.OpenAsync(new ReportEntry("Auto", "Model", "Pkg", path));
        await preview.LastRefresh;

        Assert.Empty(preview.Pages);
        Assert.Empty(preview.Parameters);
        Assert.Null(preview.Pdf);
        Assert.Equal("Select a report with a precision design.", preview.Status);
    }

    private static void AddRow(DataSetEditor dataSet, params string[] values)
    {
        DataRow row = dataSet.Table.NewRow();
        for (int i = 0; i < values.Length; i++) row[i] = values[i];
        dataSet.Table.Rows.Add(row);
    }

    [Fact]
    public async Task Typed_rows_go_with_the_request_and_a_bad_value_stops_the_render()
    {
        var (design, preview) = NewPanel();
        await design.OpenAsync(Report("Invoice"));
        ChooseRandomData(preview);
        preview.IsVisible = true;
        await preview.LastRefresh;

        DataSetEditor lines = Assert.Single(preview.Data.DataSets);
        Assert.Equal(["Id", "Amount"], lines.Fields.Select(f => f.Name));          // Total is calculated: the report computes it
        Assert.False(lines.IsGiven);

        AddRow(lines, "C-0001", "12.5");
        Assert.True(lines.IsGiven);                                                  // typing a row gives the dataset
        Assert.True(preview.Data.IsModified);
        await preview.RefreshAsync();
        DataSetRows sent = Assert.Single(Engine.Requests[^1].DataSets);
        Assert.Equal(["C-0001", "12.5"], sent.Rows.Single());
        Assert.Contains("1 dataset(s) given", preview.Status);

        lines.Table.Rows[0]["Amount"] = "12,5";
        await preview.RefreshAsync();
        Assert.Equal(2, Engine.Requests.Count);
        Assert.Contains("Lines, row 1, Amount: \"12,5\" is not a number", preview.Status);

        lines.IsGiven = false;                                                       // back to random: the rows stay, unsent
        await preview.RefreshAsync();
        Assert.Empty(Engine.Requests[^1].DataSets);
        Assert.Equal(1, lines.RowCount);
    }

    [Fact]
    public async Task The_last_renders_rows_can_be_kept_to_edit()
    {
        var (design, preview) = NewPanel();
        await design.OpenAsync(Report("Invoice"));
        ChooseRandomData(preview);
        preview.IsVisible = true;
        await preview.LastRefresh;

        DataSetEditor lines = preview.Data.DataSets[0];
        Assert.True(preview.Data.KeepRenderedRows(lines));

        Assert.True(lines.IsGiven);
        Assert.Equal(["Id 1", "Id 2"], lines.Table.Rows.Cast<DataRow>().Select(r => (string)r["Id"]));
        await preview.RefreshAsync();
        Assert.Equal("-12.25", Engine.Requests[^1].DataSets.Single().Rows[1][1]);
    }

    [Fact]
    public async Task A_saved_profile_comes_back_with_its_rows_parameters_and_row_count()
    {
        var (design, preview) = NewPanel();
        PreviewProfileViewModel data = preview.Data;
        await design.OpenAsync(Report("Invoice"));
        ChooseRandomData(preview);
        preview.IsVisible = true;
        await preview.LastRefresh;

        data.Rows = 4;                                                               // under random data: the default
        AddRow(data.DataSets[0], "C-0001", "12.5");
        preview.Parameters[0].Value = "2026-06-30";
        data.Name = "One customer";
        Assert.True(data.Save());
        Assert.False(data.IsModified);
        Assert.Equal([PreviewProfileViewModel.RandomTitle, "One customer"], data.Choices.Select(c => c.Title));
        Assert.Equal("One customer", data.SelectedChoice?.Profile?.Name);
        data.Rows = 6;                                                               // under the profile: the profile's
        Assert.True(data.IsModified);
        data.Save();
        Assert.Equal(4, data.DefaultRows);

        int renders = Engine.Requests.Count;
        data.SelectedChoice = data.Choices[0];                                       // random data: renders again
        await preview.LastRefresh;
        Assert.Equal(renders + 1, Engine.Requests.Count);
        PreviewRequest random = Engine.Requests[^1];
        Assert.Equal((4, 0, 0), (random.Rows, random.Parameters.Count, random.DataSets.Count));
        Assert.False(data.DataSets[0].IsGiven);

        data.SelectedChoice = data.Choices[1];
        await preview.LastRefresh;
        PreviewRequest saved = Engine.Requests[^1];
        Assert.Equal(6, saved.Rows);
        Assert.Equal(("FromDate", "2026-06-30"), (saved.Parameters.Single().Name, saved.Parameters.Single().Value));
        Assert.Equal(["C-0001", "12.5"], saved.DataSets.Single().Rows.Single());
        Assert.Contains("\"One customer\"", preview.Status);

        data.Delete();
        Assert.Single(data.Choices);
        Assert.Null(data.SelectedChoice?.Profile);
        Assert.False(data.HasChoice);                                                // the data is chosen again
    }

    [Fact]
    public async Task Profiles_belong_to_their_report_and_import_where_they_belong()
    {
        var (design, preview) = NewPanel();
        PreviewProfileViewModel data = preview.Data;
        await design.OpenAsync(Report("Invoice"));
        AddRow(data.DataSets[0], "C-0001", "1");
        data.Name = "Mine";
        data.Save();
        string exported = Path.Combine(_folder.Root, "Invoice.Mine.json");
        data.Export(exported);

        await design.OpenAsync(Report("Statement"));
        Assert.Single(data.Choices);                                                 // Invoice's profile is not offered here
        Assert.False(data.DataSets[0].IsGiven);

        data.Import(exported);
        Assert.Contains("for Invoice", data.Message);
        Assert.Single(data.Choices);

        await design.OpenAsync(Report("Invoice"));
        Assert.Equal(["Mine", "Mine (2)"], data.Choices.Skip(1).Select(c => c.Title));
    }

    [Fact]
    public async Task A_capture_becomes_a_profile_of_the_report_shown_and_renders_at_once()
    {
        var (design, preview) = NewPanel();
        PreviewProfileViewModel data = preview.Data;
        string capture = Path.Combine(_folder.Root, "capture.json");
        File.WriteAllText(capture, """
            { "Kind": "D365SSRSTool.Capture", "Format": 1, "DataProvider": "Dp", "Company": "USMF", "CapturedAt": "2026-12-31T08:30:00",
              "Parameters": [ { "Name": "FromDate", "Value": "2026-06-30" } ],
              "DataSets": [ { "Name": "LinesTmp", "Columns": [ "Amount", "Id" ], "Rows": [ [ "12.5", "C-1" ] ] } ] }
            """);

        data.Import(capture);                                                        // no report shown: nothing to map it to
        Assert.Contains("open the report first", data.Message);

        await design.OpenAsync(Report("Invoice"));
        ChooseRandomData(preview);
        preview.IsVisible = true;
        await preview.LastRefresh;
        data.Import(capture);
        await preview.LastRefresh;

        Assert.Equal("Capture USMF 2026-12-31 08.30", data.SelectedChoice?.Profile?.Name);
        Assert.Contains("Imported the capture of Dp", data.Message);
        PreviewRequest request = Engine.Requests[^1];
        Assert.Equal(["Id", "Amount"], request.DataSets.Single().Columns);
        Assert.Equal(["C-1", "12.5"], request.DataSets.Single().Rows.Single());
        Assert.Equal(("FromDate", "2026-06-30"), (request.Parameters.Single().Name, request.Parameters.Single().Value));
    }

    [Fact]
    public async Task An_edited_design_goes_with_the_request_until_another_design_is_shown()
    {
        var (design, preview) = NewPanel();
        await design.OpenAsync(Report("Invoice"));
        ChooseRandomData(preview);
        preview.IsVisible = true;
        await preview.LastRefresh;
        Assert.Null(Engine.Requests[^1].DesignRdl);                                 // the file as saved

        design.Document!.FindItem("Title")!.Element.GetElementsByTagName("Value")[0]!.InnerText = "Edited";
        design.MarkEdited();
        await preview.RefreshAsync();

        Assert.Contains("<Value>Edited</Value>", Engine.Requests[^1].DesignRdl);
        Assert.Contains("Invoice / Report (edits not saved):", preview.Status);

        design.SelectedDesign = design.Designs[1];                                  // another design: the edit is not carried
        await preview.LastRefresh;
        Assert.False(design.HasUnsavedChanges);
        Assert.Null(Engine.Requests[^1].DesignRdl);
    }

    [Fact]
    public async Task Restarting_the_engine_stops_it_and_renders_with_a_new_one()
    {
        var (design, preview) = NewPanel();
        await design.OpenAsync(Report("Invoice"));
        await preview.RestartEngineAsync();                                         // hidden: nothing to stop or render
        Assert.Empty(_engines);

        ChooseRandomData(preview);
        preview.IsVisible = true;
        await preview.LastRefresh;
        FakeEngine first = Engine;
        await preview.RestartEngineAsync();

        Assert.True(first.Disposed);
        Assert.Equal(2, _engines.Count);
        Assert.Single(Engine.Requests);
    }

    [Fact]
    public async Task The_fields_the_design_reads_come_first_and_typed_rows_survive_another_design()
    {
        var (design, preview) = NewPanel();
        string amount = TestRdl.Report2016(TestRdl.DataSet("Lines", "Id", "Amount"), TestRdl.Textbox("Sum", "=Sum(Fields!Amount.Value)"));
        string id = TestRdl.Report2016(TestRdl.DataSet("Lines", "Id", "Amount"), TestRdl.Textbox("Title", "=Fields!Id.Value"));
        string path = _folder.WriteReport("Pkg", "Model", "Invoice", TestRdl.AxReportWith("Invoice",
            TestRdl.AxDataSet("Lines", "Id", "Amount:System.Double"), TestRdl.AxParameter("FromDate", "System.DateTime"),
            ("Report", amount), ("Report_CN", id)));
        await design.OpenAsync(new ReportEntry("Invoice", "Model", "Pkg", path));

        DataSetEditor lines = preview.Data.DataSets.Single();
        Assert.Equal(["Amount", "Id"], lines.Fields.Select(f => f.Name));
        Assert.Equal(["Amount", "Id"], lines.Table.Columns.Cast<DataColumn>().Select(c => c.ColumnName));
        Assert.True(lines.IsUsed("amount"));
        Assert.False(lines.IsUsed("Id"));
        AddRow(lines, "12.5", "C-0001");
        lines.IsGiven = false;                                                       // kept, not sent

        design.SelectedDesign = design.Designs[1];

        lines = preview.Data.DataSets.Single();
        Assert.Equal(["Id", "Amount"], lines.Fields.Select(f => f.Name));
        Assert.False(lines.IsGiven);
        Assert.Equal(("C-0001", "12.5"), ((string)lines.Table.Rows[0]["Id"], (string)lines.Table.Rows[0]["Amount"]));
    }
}
