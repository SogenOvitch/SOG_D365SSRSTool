using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using D365KnowledgeBase.Reports;
using D365SSRSTool.Contracts;
using D365SSRSTool.Core.Catalog;
using D365SSRSTool.Core.Preview;
using WpfKit.Status;

namespace D365SSRSTool.Core.ViewModels;

/// <summary>
/// The preview panel: the design shown in the design pane, rendered by the engine with the data of <see cref="Data"/>
/// (random rows, parameter values set by hand, datasets given row by row: a data profile). Nothing renders until the
/// data is chosen for the report (random or a profile): no random rows the user did not ask for. Then, while the panel
/// is shown, a change of design, language or profile renders again; so does <see cref="RefreshAsync"/>. Requests made
/// while one renders are merged into one render of the latest state.
/// </summary>
public sealed partial class PreviewViewModel : ObservableObject, IDisposable
{
    /// <summary>The page images' resolution: WPF shows them at their real size, sharp up to 200 %.</summary>
    public const int Dpi = 192;

    public const int MaxPages = 30;

    private readonly DesignViewModel _design;
    private readonly Func<string, IPreviewEngine> _engineFactory;
    private IPreviewEngine? _engine;
    private string? _enginePackages;
    private Task _running = Task.CompletedTask;
    private bool _again;

    /// <param name="design">The design pane whose report and design are previewed.</param>
    /// <param name="engineFactory">The engine for a packages folder; throws <see cref="EngineException"/> when there is none.</param>
    /// <param name="profiles">Where data profiles are kept; the user's <see cref="PreviewProfileStore.DefaultRoot"/> when null.</param>
    public PreviewViewModel(DesignViewModel design, Func<string, IPreviewEngine> engineFactory, PreviewProfileStore? profiles = null)
    {
        _design = design;
        Activities = design.Activities;
        _engineFactory = engineFactory;
        Data = new PreviewProfileViewModel(profiles ?? new PreviewProfileStore(PreviewProfileStore.DefaultRoot));
        Data.Applied += (_, _) =>
        {
            if (IsVisible) _ = RefreshAsync();
        };
        _design.PropertyChanged += OnDesignChanged;
    }

    /// <summary>What the app is busy with, the design pane's: a render, with the engine's step.</summary>
    public ActivityTracker Activities { get; }

    /// <summary>The data the preview renders with: random, or a data profile being chosen and edited.</summary>
    public PreviewProfileViewModel Data { get; }

    /// <summary>The panel is shown; showing it renders the design shown.</summary>
    [ObservableProperty]
    public partial bool IsVisible { get; set; }

    [ObservableProperty]
    public partial bool IsBusy { get; private set; }

    [ObservableProperty]
    public partial string Status { get; private set; } = ChooseData;

    /// <summary>The status while no data is chosen.</summary>
    public const string ChooseData = "Choose the data above, Random data or a profile of this report: the design renders with it.";

    /// <summary>1 = 100 %.</summary>
    [ObservableProperty]
    public partial double Zoom { get; set; } = 1;

    [ObservableProperty]
    public partial int PageCount { get; private set; }

    /// <summary>The PDF of the last render (every page), in the engine's temporary folder.</summary>
    [ObservableProperty]
    public partial string? Pdf { get; private set; }

    public ObservableCollection<PreviewPage> Pages { get; } = [];

    /// <summary>
    /// The report's parameters with the values of the last render, visible ones first. Editing one pins it: the value goes
    /// with every render (and into the profile when saved) until <see cref="Unpin"/>.
    /// </summary>
    public ObservableCollection<PreviewParameterRow> Parameters { get; } = [];

    /// <summary>The renderer's warnings, then what the preview could not reproduce.</summary>
    public ObservableCollection<string> Notes { get; } = [];

    /// <summary>The render in progress or last finished (for tests and the <c>--capture</c> switch).</summary>
    public Task LastRefresh => _running;

    partial void OnIsVisibleChanged(bool value)
    {
        if (value) _ = RefreshAsync();
    }

    private void OnDesignChanged(object? sender, PropertyChangedEventArgs e)
    {
        // The data follows the report: its datasets and profiles once a design of it is shown (the file is read by then).
        if (e.PropertyName == nameof(DesignViewModel.SelectedDesign))
        {
            bool shown = _design.SelectedDesign is not null;
            Data.Use(shown ? _design.Report?.Name : null, shown ? _design.ReportFile : null, shown ? _design.UsedFields : null);
        }

        // Not on Report: opening a report clears the design first, then selects the new report's first design.
        // An edit, undo or redo renders the design as it is now; a render running is followed by one more.
        if (e.PropertyName is nameof(DesignViewModel.SelectedDesign) or nameof(DesignViewModel.LabelLanguage) or nameof(DesignViewModel.EditVersion) && IsVisible)
            _ = RefreshAsync();
    }

    /// <summary>Renders the design shown; while a render runs, one more follows it with the state at its end.</summary>
    public Task RefreshAsync()
    {
        if (!_running.IsCompleted)
        {
            _again = true;
            return _running;
        }
        return _running = RunAsync();
    }

    private async Task RunAsync()
    {
        do
        {
            _again = false;
            await RenderAsync();
        }
        while (_again);
    }

    private async Task RenderAsync()
    {
        ReportEntry? report = _design.Report;
        AxReportDesignEntry? design = _design.SelectedDesign;
        if (report is null || design is null)
        {
            Clear();
            Status = "Select a report with a precision design.";
            return;
        }
        if (!Data.HasChoice)
        {
            Clear();
            Status = ChooseData;
            return;
        }

        var request = new PreviewRequest
        {
            Report = report.Name,
            ReportFile = report.FilePath,
            Design = design.Name,
            Language = _design.LabelLanguage,
            Dpi = Dpi,
            MaxPages = MaxPages,
        };
        if (Data.Validate() is { } problem)
        {
            Status = problem + " Correct it in the data, then Refresh.";
            return;
        }
        Data.Apply(request);
        bool edited = _design.HasUnsavedChanges;
        if (edited) request.DesignRdl = _design.CurrentDesignText();

        IsBusy = true;
        string title = $"{report.Name} / {design.Name}";
        Status = _engine is null
            ? $"Starting the engine for {title} (the first preview loads the F&O metadata and labels)..."
            : $"Rendering {title}...";
        using ActivityTracker.Activity activity = Activities.Begin($"Preview of {title}...");
        bool answered = false;
        // The engine's steps, posted to the UI: one that arrives after the answer must not replace its status.
        var progress = new Progress<string>(step =>
        {
            if (answered) return;
            Status = $"{title}: {step}";
            activity.Text = $"Preview of {title}: {step}";
        });
        try
        {
            PreviewResponse response = await Engine().PreviewAsync(request, progress);
            answered = true;
            Show(response, report.Name, edited ? design.Name + " (edits not saved)" : design.Name);
        }
        catch (EngineException ex)
        {
            Status = ex.Message;
        }
        catch (IOException ex)
        {
            Status = "Could not read the preview: " + ex.Message;
        }
        finally
        {
            answered = true;
            IsBusy = false;
        }
    }

    private void Show(PreviewResponse response, string report, string design)
    {
        Pages.Clear();
        for (int i = 0; i < response.PageImages.Count; i++) Pages.Add(PreviewPage.FromPng(response.PageImages[i], i + 1, Dpi));
        PageCount = response.PageCount;
        Pdf = response.Pdf;

        Parameters.Clear();
        foreach (PreviewParameterInfo p in response.Parameters.OrderBy(p => p.IsHidden))
        {
            var row = new PreviewParameterRow(p.Name, p.DataType, p.Prompt, p.IsHidden, p.Value) { IsPinned = Data.IsPinned(p.Name) };
            row.PropertyChanged += OnParameterEdited;
            Parameters.Add(row);
        }
        Data.LastRendered = response.DataSets;

        Notes.Clear();
        foreach (string note in response.Warnings.Concat(response.Notes)) Notes.Add(note);

        string generated = response.GenerateMilliseconds > 0 ? $"generated in {response.GenerateMilliseconds / 1000.0:N1} s, " : string.Empty;
        Status = $"{report} / {design}: {PageCount} page(s); {DataText()}; {generated}rendered in {response.RenderMilliseconds / 1000.0:N1} s.";
    }

    /// <summary>What the render used, for the status: <c>random data, 3 row(s) per dataset</c>, <c>"Two customers" (edited): 1 dataset(s) given...</c>.</summary>
    private string DataText()
    {
        string source = Data.SelectedChoice?.Profile is { } profile ? $"\"{profile.Name}\"" : "random data";
        if (Data.IsModified) source += " (edited)";
        int given = Data.GivenCount;
        return given == 0
            ? $"{source}, {Data.Rows} row(s) per dataset"
            : $"{source}: {given} dataset(s) given, {Data.Rows} random row(s) for the others";
    }

    private void OnParameterEdited(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not PreviewParameterRow row || e.PropertyName != nameof(PreviewParameterRow.Value)) return;
        Data.Pin(row.Name, row.Value);
        row.IsPinned = true;
    }

    /// <summary>Lets the preview choose this parameter's value again, from the next render.</summary>
    public void Unpin(PreviewParameterRow row)
    {
        Data.Unpin(row.Name);
        row.IsPinned = false;
    }

    private void Clear()
    {
        Pages.Clear();
        Parameters.Clear();
        Notes.Clear();
        PageCount = 0;
        Pdf = null;
    }

    private IPreviewEngine Engine()
    {
        string folder = _design.PackagesFolder;
        if (_engine is not null && string.Equals(_enginePackages, folder, StringComparison.OrdinalIgnoreCase)) return _engine;

        _engine?.Dispose();
        _engine = null;
        _engine = _engineFactory(folder);
        _enginePackages = folder;
        return _engine;
    }

    /// <summary>The schema errors of a design's RDL, checked by the engine the preview uses (started if need be).</summary>
    public Task<ValidateResponse> ValidateAsync(string rdl, CancellationToken cancellationToken = default) =>
        Engine().ValidateAsync(rdl, cancellationToken);

    /// <summary>Deploys a report as saved, by the engine the preview uses (started if need be).</summary>
    public Task<DeployResponse> DeployAsync(DeployRequest request, IProgress<string>? progress = null, CancellationToken cancellationToken = default) =>
        Engine().DeployAsync(request, progress, cancellationToken);

    /// <summary>Restores datasets of a report, by the engine the preview uses (started if need be).</summary>
    public Task<RestoreResponse> RestoreAsync(RestoreRequest request, IProgress<string>? progress = null, CancellationToken cancellationToken = default) =>
        Engine().RestoreAsync(request, progress, cancellationToken);

    /// <summary>Changes a report parameter, by the engine the preview uses (started if need be).</summary>
    public Task<ParameterResponse> EditParameterAsync(ParameterRequest request, IProgress<string>? progress = null, CancellationToken cancellationToken = default) =>
        Engine().EditParameterAsync(request, progress, cancellationToken);

    /// <summary>Creates a report, by the engine the preview uses (started if need be).</summary>
    public Task<CreateReportResponse> CreateReportAsync(CreateReportRequest request, IProgress<string>? progress = null, CancellationToken cancellationToken = default) =>
        Engine().CreateReportAsync(request, progress, cancellationToken);

    /// <summary>Lists what a new dataset can read, by the engine the preview uses (started if need be).</summary>
    public Task<SourcesResponse> FindSourcesAsync(SourcesRequest request, CancellationToken cancellationToken = default) =>
        Engine().FindSourcesAsync(request, cancellationToken);

    /// <summary>
    /// Stops the engine; the next render starts a new one, which reads the F&amp;O metadata and the labels again (as they
    /// are now on disk, after a change saved in Visual Studio). Renders again when the panel is shown.
    /// </summary>
    public Task RestartEngineAsync()
    {
        _engine?.Dispose();
        _engine = null;
        Status = "Engine stopped: the next preview starts a new one.";
        return IsVisible ? RefreshAsync() : Task.CompletedTask;
    }

    /// <summary>Copies the last render's PDF to <paramref name="path"/>.</summary>
    /// <exception cref="IOException">No PDF, or the copy failed.</exception>
    public void SavePdf(string path)
    {
        if (Pdf is null || !File.Exists(Pdf)) throw new IOException("There is no rendered PDF: refresh the preview first.");
        File.Copy(Pdf, path, overwrite: true);
    }

    public void Dispose()
    {
        _design.PropertyChanged -= OnDesignChanged;
        _engine?.Dispose();
        _engine = null;
    }
}
