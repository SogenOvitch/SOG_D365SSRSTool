using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using D365KnowledgeBase.Devbox;
using D365SSRSTool.Core.Catalog;
using WpfKit.Status;

namespace D365SSRSTool.Core.ViewModels;

/// <summary>
/// The report explorer: a PackagesLocalDirectory, the models that hold reports, and the reports filtered by model
/// and by name.
/// </summary>
public sealed partial class ExplorerViewModel : ObservableObject
{
    /// <summary>Shown first in the model list; selecting it clears the model filter.</summary>
    public const string AllModels = "(All models)";

    private readonly Func<string, ReportCatalog> _loadCatalog;
    private ReportCatalog _catalog = ReportCatalog.Empty;

    public ExplorerViewModel(ActivityTracker? activities = null) : this(ReportCatalog.Load, activities)
    {
    }

    /// <summary>For tests: how a folder becomes a catalog.</summary>
    public ExplorerViewModel(Func<string, ReportCatalog> loadCatalog, ActivityTracker? activities = null)
    {
        _loadCatalog = loadCatalog;
        Activities = activities ?? new ActivityTracker();
    }

    /// <summary>What the app is busy with (shared with the other panes): listing the reports.</summary>
    public ActivityTracker Activities { get; }

    [ObservableProperty]
    public partial string PackagesFolder { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string SelectedModel { get; set; } = AllModels;

    [ObservableProperty]
    public partial string SearchText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial ReportEntry? SelectedReport { get; set; }

    [ObservableProperty]
    public partial bool IsLoading { get; set; }

    [ObservableProperty]
    public partial string Status { get; set; } = "No packages folder loaded.";

    public ObservableCollection<string> Models { get; } = [AllModels];

    public ObservableCollection<ReportEntry> Reports { get; } = [];

    /// <summary>Every report of the packages folder, whatever is searched for.</summary>
    public IReadOnlyList<ReportEntry> AllReports => _catalog.Reports;

    /// <summary>The model filter as the catalog takes it: null for every model.</summary>
    public string? ModelFilter => SelectedModel == AllModels ? null : SelectedModel;

    /// <summary>
    /// Opens <see cref="PackagesFolder"/>, or the detected PackagesLocalDirectory when none is set. A saved model
    /// filter that no longer holds reports falls back to every model.
    /// </summary>
    [RelayCommand]
    public async Task LoadAsync()
    {
        if (string.IsNullOrWhiteSpace(PackagesFolder))
            PackagesFolder = PackagesLocalDirectory.Detect() ?? string.Empty;

        if (string.IsNullOrWhiteSpace(PackagesFolder) || !PackagesLocalDirectory.LooksValid(PackagesFolder))
        {
            _catalog = ReportCatalog.Empty;
            RefreshModels();
            ApplyFilter();
            Status = string.IsNullOrWhiteSpace(PackagesFolder)
                ? "No PackagesLocalDirectory found: choose one."
                : $"Not a packages folder (no package with a Descriptor folder): {PackagesFolder}";
            return;
        }

        IsLoading = true;
        Status = $"Listing reports in {PackagesFolder}...";
        using ActivityTracker.Activity activity = Activities.Begin($"Listing the reports of {PackagesFolder}...");
        try
        {
            string folder = PackagesFolder;
            _catalog = await Task.Run(() => _loadCatalog(folder));
            RefreshModels();
            ApplyFilter();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _catalog = ReportCatalog.Empty;
            RefreshModels();
            ApplyFilter();
            Status = $"Could not list the reports: {ex.Message}";
        }
        finally
        {
            IsLoading = false;
        }
    }

    /// <summary>Lists a report just created and selects it; a filter that would hide it is cleared.</summary>
    public void Add(ReportEntry report)
    {
        _catalog = _catalog.With(report);
        RefreshModels();
        if (ModelFilter is { } model && !string.Equals(model, report.Model, StringComparison.OrdinalIgnoreCase)) SelectedModel = AllModels;
        if (!report.Name.Contains(SearchText.Trim(), StringComparison.OrdinalIgnoreCase)) SearchText = string.Empty;
        ApplyFilter();
        SelectedReport = report;
    }

    partial void OnSelectedModelChanged(string value) => ApplyFilter();

    partial void OnSearchTextChanged(string value) => ApplyFilter();

    private void RefreshModels()
    {
        string keep = SelectedModel;
        Models.Clear();
        Models.Add(AllModels);
        foreach (string model in _catalog.Models) Models.Add(model);

        // The saved filter survives a reload when its model still has reports.
        SelectedModel = Models.FirstOrDefault(m => string.Equals(m, keep, StringComparison.OrdinalIgnoreCase)) ?? AllModels;
    }

    private void ApplyFilter()
    {
        ReportEntry? keep = SelectedReport;
        Reports.Clear();
        foreach (ReportEntry report in _catalog.Filter(ModelFilter, SearchText)) Reports.Add(report);
        SelectedReport = keep is not null && Reports.Contains(keep) ? keep : null;

        if (_catalog.Reports.Count > 0)
            Status = $"{Reports.Count} of {_catalog.Reports.Count} reports, {_catalog.Models.Count} models with reports.";
    }
}
