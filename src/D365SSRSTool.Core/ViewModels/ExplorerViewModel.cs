using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using D365KnowledgeBase.Devbox;
using D365SSRSTool.Core.Catalog;
using WpfKit.Status;

namespace D365SSRSTool.Core.ViewModels;

/// <summary>
/// The report explorer: a PackagesLocalDirectory, the models that hold reports, and the reports filtered by model
/// and by name. On a unified developer environment, two folders stand for the PackagesLocalDirectory (<see cref="MetadataLocator"/>).
/// </summary>
public sealed partial class ExplorerViewModel : ObservableObject
{
    /// <summary>Shown first in the model list; selecting it clears the model filter.</summary>
    public const string AllModels = "(All models)";

    private readonly Func<string, ReportCatalog> _loadCatalog;
    private ReportCatalog _catalog = ReportCatalog.Empty;
    private (string Own, string Reference) _detected = (string.Empty, string.Empty);   // the unified environment's folders as last detected

    public ExplorerViewModel(ActivityTracker? activities = null) : this(ReportCatalog.Load, activities)
    {
    }

    /// <summary>For tests: how a folder becomes a catalog.</summary>
    public ExplorerViewModel(Func<string, ReportCatalog> loadCatalog, ActivityTracker? activities = null)
    {
        _loadCatalog = loadCatalog;
        Activities = activities ?? new ActivityTracker();
    }

    /// <summary>How the metadata of the machine is found (replaced by tests).</summary>
    public MetadataLocator Locator { get; init; } = new();

    /// <summary>What the app is busy with (shared with the other panes): listing the reports.</summary>
    public ActivityTracker Activities { get; }

    public IReadOnlyList<MetadataSourceChoice> Sources { get; } =
    [
        new(MetadataSource.Automatic, "Automatic"),
        new(MetadataSource.DevelopmentBox, "Development box"),
        new(MetadataSource.Unified, "Unified (UDE)"),
    ];

    /// <summary>The user's choice; <see cref="IsUnified"/> says what it came to.</summary>
    [ObservableProperty]
    public partial MetadataSource Source { get; set; }

    /// <summary>The metadata is a unified environment's: chosen, or found by Automatic for want of a packages folder.</summary>
    [ObservableProperty]
    public partial bool IsUnified { get; private set; }

    /// <summary>The PackagesLocalDirectory of a development box; empty: detect it.</summary>
    [ObservableProperty]
    public partial string PackagesFolder { get; set; } = string.Empty;

    /// <summary>Unified environment: the folder of the developer's models; empty: as Visual Studio is configured.</summary>
    [ObservableProperty]
    public partial string OwnModelsFolder { get; set; } = string.Empty;

    /// <summary>Unified environment: Microsoft's packages, and other reference folders, separated by ';'; empty: as Visual Studio is configured.</summary>
    [ObservableProperty]
    public partial string ReferenceFolders { get; set; } = string.Empty;

    /// <summary>
    /// The packages folder everything is read from and saved to: <see cref="PackagesFolder"/>, or the links to the two
    /// folders of a unified environment.
    /// </summary>
    [ObservableProperty]
    public partial string MetadataFolder { get; private set; } = string.Empty;

    /// <summary>The folder to save in the settings: empty when it is what Visual Studio is configured for, which changes with each version.</summary>
    public string OwnModelsFolderSetting => Same(OwnModelsFolder, _detected.Own) ? string.Empty : OwnModelsFolder;

    /// <summary>As <see cref="OwnModelsFolderSetting"/>, for the reference folders.</summary>
    public string ReferenceFoldersSetting => Same(ReferenceFolders, _detected.Reference) ? string.Empty : ReferenceFolders;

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
    /// Opens <see cref="PackagesFolder"/>, or the detected PackagesLocalDirectory when none is set, or else the unified
    /// environment detected (<see cref="Source"/> can ask for either). A saved model filter that no longer holds reports
    /// falls back to every model.
    /// </summary>
    [RelayCommand]
    public async Task LoadAsync()
    {
        if (Source != MetadataSource.Unified && string.IsNullOrWhiteSpace(PackagesFolder))
            PackagesFolder = Locator.DetectDevelopmentBox() ?? string.Empty;

        // A folder that is set is never replaced by the unified environment, even a wrong one: the user is told instead.
        IsUnified = Source == MetadataSource.Unified ||
                    (Source == MetadataSource.Automatic && string.IsNullOrWhiteSpace(PackagesFolder) && Locator.DetectUnified() is not null);
        if (IsUnified)
        {
            await LoadUnifiedAsync();
            return;
        }

        MetadataFolder = PackagesFolder;
        if (string.IsNullOrWhiteSpace(PackagesFolder) || !PackagesLocalDirectory.LooksValid(PackagesFolder))
        {
            ShowNothing(string.IsNullOrWhiteSpace(PackagesFolder)
                ? "No PackagesLocalDirectory found: choose one."
                : $"Not a packages folder (no package with a Descriptor folder): {PackagesFolder}");
            return;
        }

        string folder = PackagesFolder;
        await ListAsync(folder, () => folder);
    }

    private async Task LoadUnifiedAsync()
    {
        // What was detected before is detected again: Visual Studio's configuration follows the version of the environment.
        bool own = OwnModelsFolderSetting.Length == 0, reference = ReferenceFoldersSetting.Length == 0;
        if (own || reference)
        {
            UnifiedEnvironment? environment = Locator.DetectUnified();
            _detected = (environment?.ModelStoreFolder ?? string.Empty, string.Join("; ", environment?.ReferencePackagesPaths ?? []));
            if (own) OwnModelsFolder = _detected.Own;
            if (reference) ReferenceFolders = _detected.Reference;
        }

        string[] folders = [.. ReferenceFolders.Split(';').Prepend(OwnModelsFolder).Select(f => f.Trim()).Where(f => f.Length > 0)];
        string? problem = string.IsNullOrWhiteSpace(OwnModelsFolder) || string.IsNullOrWhiteSpace(ReferenceFolders)
            ? "No unified environment is configured in Visual Studio: choose the folder of your models and Microsoft's packages folder."
            : folders.FirstOrDefault(f => !Directory.Exists(f)) is { } missing ? $"Folder not found: {missing}"
            : !folders.Skip(1).Any(PackagesLocalDirectory.LooksValid) ? $"Not a packages folder (no package with a Descriptor folder): {ReferenceFolders}"
            : null;
        if (problem is not null)
        {
            MetadataFolder = string.Empty;
            ShowNothing(problem);
            return;
        }
        await ListAsync(OwnModelsFolder.Trim(), () => Locator.Merge(folders));
    }

    /// <summary>Lists the reports of the packages folder <paramref name="open"/> gives, in the background.</summary>
    private async Task ListAsync(string shown, Func<string> open)
    {
        IsLoading = true;
        Status = $"Listing reports in {shown}...";
        using ActivityTracker.Activity activity = Activities.Begin($"Listing the reports of {shown}...");
        try
        {
            string folder = await Task.Run(open);
            MetadataFolder = folder;
            _catalog = await Task.Run(() => _loadCatalog(folder));
            RefreshModels();
            ApplyFilter();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            ShowNothing($"Could not list the reports: {ex.Message}");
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

    private void ShowNothing(string status)
    {
        _catalog = ReportCatalog.Empty;
        RefreshModels();
        ApplyFilter();
        Status = status;
    }

    private static bool Same(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

    // Set on a development box, the folder is in use at once, as it always was, before its reports are listed.
    partial void OnPackagesFolderChanged(string value)
    {
        if (!IsUnified) MetadataFolder = value;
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
