using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using D365KnowledgeBase.Devbox;
using D365SSRSTool.Core.Catalog;
using D365SSRSTool.Core.Preview;
using WpfKit.Status;

namespace D365SSRSTool.Core.ViewModels;

/// <summary>
/// The main window: the explorer on the left, the design of the report selected there on the right, and its preview
/// beside the design.
/// </summary>
public sealed class MainViewModel : ObservableObject, IDisposable
{
    /// <summary>The design pane and its preview share the explorer's <see cref="ExplorerViewModel.Activities"/>.</summary>
    public MainViewModel(ExplorerViewModel explorer) : this(explorer, new DesignViewModel(explorer.Activities))
    {
    }

    public MainViewModel(ExplorerViewModel explorer, DesignViewModel design)
        : this(explorer, design, new PreviewViewModel(design, DefaultEngine))
    {
    }

    public MainViewModel(ExplorerViewModel explorer, DesignViewModel design, PreviewViewModel preview)
    {
        Explorer = explorer;
        Design = design;
        Preview = preview;
        Design.PackagesFolder = explorer.MetadataFolder;
        Design.ValidateRdl ??= (rdl, cancellationToken) => Preview.ValidateAsync(rdl, cancellationToken);   // the preview's engine
        Design.DeployReport ??= Preview.DeployAsync;                                                       // the same engine
        Design.RestoreDataSets ??= Preview.RestoreAsync;
        Design.EditReportParameter ??= Preview.EditParameterAsync;
        Design.FindDataSetSources ??= Preview.FindSourcesAsync;
        Design.ListReports ??= () => Explorer.AllReports;
        explorer.PropertyChanged += OnExplorerChanged;
    }

    public ExplorerViewModel Explorer { get; }

    public DesignViewModel Design { get; }

    public PreviewViewModel Preview { get; }

    /// <summary>What the app is busy with, for the status bar: the explorer's, which the other panes share by default.</summary>
    public ActivityTracker Activities => Explorer.Activities;

    /// <summary>The opening of the report last selected (for tests and the <c>--capture</c> switch).</summary>
    public Task OpenTask { get; private set; } = Task.CompletedTask;

    /// <summary>The dialog's model for a new report of the packages folder, the model filtered on proposed.</summary>
    public async Task<NewReportViewModel> CreateNewReportAsync()
    {
        string folder = Explorer.MetadataFolder;
        IReadOnlyList<ModelDescriptor> models = await Task.Run(() => NewReportViewModel.ModelsOf(folder));
        return new NewReportViewModel(models, Explorer.AllReports, new NewDataSetViewModel(Preview.FindSourcesAsync), Preview.CreateReportAsync, Explorer.ModelFilter ?? Design.Report?.Model);
    }

    /// <summary>Lists the report created and opens it.</summary>
    public async Task ShowCreatedAsync(ReportEntry report, string notice = "")
    {
        Explorer.Add(report);
        await OpenTask;
        if (Design.Report == report) Design.Status = $"Created {report.Name} in {report.Model}. To build it with the model, add it to a Visual Studio project from the AOT. {notice}".TrimEnd();
    }

    /// <summary>The engine beside the app or in the source tree (<see cref="EngineLocator"/>).</summary>
    private static IPreviewEngine DefaultEngine(string packagesFolder)
    {
        string app = AppContext.BaseDirectory;
        string path = EngineLocator.Find(app) ?? throw new EngineException(EngineLocator.NotFoundMessage(app));
        return new EngineClient(path, packagesFolder);
    }

    /// <summary>The edits were kept: the list goes back to the report shown, once its own change is over.</summary>
    private async Task KeepReportAsync()
    {
        await Task.Yield();
        Explorer.SelectedReport = Design.Report;
    }

    private void OnExplorerChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ExplorerViewModel.MetadataFolder))
            Design.PackagesFolder = Explorer.MetadataFolder;
        else if (e.PropertyName == nameof(ExplorerViewModel.IsUnified))
            Design.HasReportServer = !Explorer.IsUnified;
        else if (e.PropertyName == nameof(ExplorerViewModel.SelectedReport) && Explorer.SelectedReport != Design.Report)
        {
            // A search that hides the report shown leaves it shown while it has edits not saved.
            if (Explorer.SelectedReport is null && Design.HasUnsavedChanges) return;
            if (Design.CanLeave())
                OpenTask = Design.OpenAsync(Explorer.SelectedReport);
            else
                OpenTask = KeepReportAsync();          // awaited as an opening is, by tests
        }
    }

    /// <summary>Stops the engine process, if one was started.</summary>
    public void Dispose() => Preview.Dispose();
}
