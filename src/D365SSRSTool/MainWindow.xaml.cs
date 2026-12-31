using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using D365KnowledgeBase.Reports;
using D365SSRSTool.Contracts;
using D365SSRSTool.Core.Design;
using D365SSRSTool.Core.Preview;
using D365SSRSTool.Core.ViewModels;
using Microsoft.Win32;
using WpfKit.Settings;
using WpfKit.Windows;

namespace D365SSRSTool;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;
    private readonly JsonSettingsStore<AppSettings> _settings;
    private double _previewShare = 0.5;
    private bool _closeWithoutAsking;           // saved on the way out, or a capture: closed without asking about edits
    private bool _settingProperty;
    private int _labelLookups;

    public MainWindow(MainViewModel viewModel, JsonSettingsStore<AppSettings> settings)
    {
        InitializeComponent();
        Title += " " + typeof(MainWindow).Assembly.GetName().Version?.ToString(3);
        _viewModel = viewModel;
        _settings = settings;
        DataContext = viewModel;

        AppSettings s = settings.Settings;
        this.ApplyPlacement(s.Window);
        if (s.ExplorerWidth >= ExplorerColumn.MinWidth) ExplorerColumn.Width = new GridLength(s.ExplorerWidth);
        viewModel.Explorer.Source = s.Environment;
        viewModel.Explorer.PackagesFolder = s.PackagesFolder;
        viewModel.Explorer.OwnModelsFolder = s.OwnModelsFolder;
        viewModel.Explorer.ReferenceFolders = s.ReferenceFolders;
        if (!string.IsNullOrEmpty(s.SelectedModel)) viewModel.Explorer.SelectedModel = s.SelectedModel;
        Share(ReportListRow, DesignTreeRow, s.ReportListShare);
        Share(PropertiesColumn, ExpressionColumn, s.PropertiesShare);
        if (s.ExpressionPanelHeight >= ExpressionRow.MinHeight) ExpressionRow.Height = new GridLength(s.ExpressionPanelHeight);
        if (s.ExpressionListWidth >= ExpressionListColumn.MinWidth) ExpressionListColumn.Width = new GridLength(s.ExpressionListWidth);
        if (s.ReferenceWidth >= ReferenceMinWidth) _referenceWidth = s.ReferenceWidth;
        DesignViewModel design = viewModel.Design;
        design.Zoom = Math.Clamp(s.Zoom, 0.25, 4);
        design.LabelLanguage = string.IsNullOrWhiteSpace(s.LabelLanguage) ? design.LabelLanguage : s.LabelLanguage;
        design.ShowExpressions = s.ShowExpressions;
        design.ShowLabelText = s.ShowLabelText;
        design.OutlineSearch.IsFiltered = s.OutlineSearchFilter;
        design.DataSearch.IsFiltered = s.DataSearchFilter;
        design.TableRequested += Design_TableRequested;
        design.ItemRequested += Design_ItemRequested;
        PreviewViewModel preview = viewModel.Preview;
        preview.Zoom = Math.Clamp(s.PreviewZoom, 0.25, 2);
        preview.Data.DefaultRows = Math.Clamp(s.PreviewRows, 0, 1000);
        preview.Data.Rows = preview.Data.DefaultRows;
        ShowPreviewParameters.IsChecked = s.PreviewShowParameters;
        ShowPreviewData.IsChecked = s.PreviewShowData;
        ShowPreviewNotes.IsChecked = s.PreviewShowNotes;
        _previewShare = s.PreviewShare is > 0.1 and < 0.9 ? s.PreviewShare : 0.5;
        preview.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(PreviewViewModel.IsVisible)) ShowPreviewColumn(preview.IsVisible);
        };
        ShowPreviewColumn(false);
        preview.IsVisible = s.ShowPreview;

        Loaded += (_, _) =>
        {
            if (settings.LoadError is { } error)
                MessageBox.Show(this, error, Title, MessageBoxButton.OK, MessageBoxImage.Warning);
            LoadTask = viewModel.Explorer.LoadAsync();
        };
        Closing += OnClosing;
        PreviewKeyDown += OnPreviewKeyDown;
        KeyDown += OnKeyDown;
        OutlineTree.ContextMenu = DesignSurfaceControl.ContextMenu;      // one menu, on the design and in the outline
        design.ConfirmDiscard = question =>
            MessageBox.Show(this, question, Title, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;
    }

    /// <summary>The first listing of the reports, started when the window is loaded.</summary>
    public Task LoadTask { get; private set; } = Task.CompletedTask;

    /// <summary>Saves what the window shows as a PNG (the <c>--capture</c> switch).</summary>
    public void SaveSnapshot(string path) => SaveSnapshot(this, path);

    /// <summary>Saves what <paramref name="window"/> shows as a PNG.</summary>
    public static void SaveSnapshot(Window window, string path)
    {
        window.UpdateLayout();
        var visual = (FrameworkElement)window.Content;
        var dpi = VisualTreeHelper.GetDpi(window);
        // The content renders at its margin's offset: the picture holds the margin too, or loses its right and bottom.
        double width = visual.ActualWidth + visual.Margin.Left + visual.Margin.Right;
        double height = visual.ActualHeight + visual.Margin.Top + visual.Margin.Bottom;
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(width * dpi.DpiScaleX), (int)Math.Ceiling(height * dpi.DpiScaleY),
                                            dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        // The window background is on the window, not on its content: paint it first.
        var background = new DrawingVisual();
        using (DrawingContext dc = background.RenderOpen())
            dc.DrawRectangle(window.Background, null, new Rect(0, 0, width, height));
        bitmap.Render(background);
        bitmap.Render(visual);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        using FileStream file = File.Create(path);
        encoder.Save(file);
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (!_closeWithoutAsking && _viewModel.Design.HasUnsavedChanges)
        {
            DesignViewModel design = _viewModel.Design;
            MessageBoxResult answer = MessageBox.Show(this,
                $"The edits of {design.Report?.Name} / {design.SelectedDesign?.Name} are not saved. Save them before closing?",
                Title, MessageBoxButton.YesNoCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel);
            if (answer == MessageBoxResult.Cancel)
            {
                e.Cancel = true;
                return;
            }
            if (answer == MessageBoxResult.Yes)
            {
                e.Cancel = true;                          // saved first: closed once written, left open if refused
                _ = SaveThenCloseAsync();
                return;
            }
        }

        AppSettings s = _settings.Settings;
        s.Window = this.CapturePlacement();
        s.ExplorerWidth = ExplorerColumn.ActualWidth;
        s.Environment = _viewModel.Explorer.Source;
        s.PackagesFolder = _viewModel.Explorer.PackagesFolder;
        s.OwnModelsFolder = _viewModel.Explorer.OwnModelsFolderSetting;
        s.ReferenceFolders = _viewModel.Explorer.ReferenceFoldersSetting;
        s.SelectedModel = _viewModel.Explorer.ModelFilter ?? string.Empty;
        s.ReportListShare = ShareOf(ReportListRow.ActualHeight, DesignTreeRow.ActualHeight, s.ReportListShare);
        s.PropertiesShare = ShareOf(PropertiesColumn.ActualWidth, ExpressionColumn.ActualWidth, s.PropertiesShare);
        s.ExpressionPanelHeight = ExpressionRow.ActualHeight;
        s.ExpressionListWidth = ExpressionListColumn.Width.Value;       // the width chosen, also when a narrow window shows less
        s.ReferenceWidth = ReferenceWidth;
        s.Zoom = _viewModel.Design.Zoom;
        s.LabelLanguage = _viewModel.Design.LabelLanguage;
        s.ShowExpressions = _viewModel.Design.ShowExpressions;
        s.ShowLabelText = _viewModel.Design.ShowLabelText;
        s.OutlineSearchFilter = _viewModel.Design.OutlineSearch.IsFiltered;
        s.DataSearchFilter = _viewModel.Design.DataSearch.IsFiltered;
        s.ShowPreview = _viewModel.Preview.IsVisible;
        s.PreviewShare = PreviewColumn.ActualWidth > 0 ? ShareOf(PreviewColumn.ActualWidth, DesignColumn.ActualWidth, _previewShare) : _previewShare;
        s.PreviewZoom = _viewModel.Preview.Zoom;
        s.PreviewRows = _viewModel.Preview.Data.DefaultRows;
        s.PreviewShowParameters = ShowPreviewParameters.IsChecked == true;
        s.PreviewShowData = ShowPreviewData.IsChecked == true;
        s.PreviewShowNotes = ShowPreviewNotes.IsChecked == true;
        _settings.Save();
    }

    /// <summary>Shows or hides the preview column beside the design; its share of the width is kept while hidden.</summary>
    private void ShowPreviewColumn(bool visible)
    {
        if (!visible && PreviewColumn.ActualWidth > 0)
            _previewShare = ShareOf(PreviewColumn.ActualWidth, DesignColumn.ActualWidth, _previewShare);

        PreviewPanel.Visibility = PreviewSplitter.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        PreviewSplitterColumn.Width = new GridLength(visible ? 5 : 0);
        PreviewColumn.MinWidth = visible ? 200 : 0;
        if (visible) Share(PreviewColumn, DesignColumn, _previewShare);
        else
        {
            PreviewColumn.Width = new GridLength(0);
            DesignColumn.Width = new GridLength(1, GridUnitType.Star);
        }
    }

    private void RefreshPreview_Click(object sender, RoutedEventArgs e) => _ = _viewModel.Preview.RefreshAsync();

    private void RestartEngine_Click(object sender, RoutedEventArgs e) => _ = _viewModel.Preview.RestartEngineAsync();

    private void ResetParameter_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is PreviewParameterRow row) _viewModel.Preview.Unpin(row);
    }

    private void SaveProfile_Click(object sender, RoutedEventArgs e)
    {
        PreviewProfileViewModel data = _viewModel.Preview.Data;
        if (data.SaveReplacesAnother
            && MessageBox.Show(this, $"Replace the profile \"{data.Name.Trim()}\" with this data?", Title, MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            return;
        ProfileFileAction(data.Save);
    }

    private void DeleteProfile_Click(object sender, RoutedEventArgs e)
    {
        PreviewProfileViewModel data = _viewModel.Preview.Data;
        if (data.SelectedChoice?.Profile is not { } profile) return;
        if (MessageBox.Show(this, $"Delete the profile \"{profile.Name}\" of {data.Report}? Its file is deleted; this cannot be undone.",
                            Title, MessageBoxButton.OKCancel, MessageBoxImage.Warning) == MessageBoxResult.OK)
            ProfileFileAction(data.Delete);
    }

    private void ImportProfile_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Import a data profile or a capture from D365", Filter = ProfileFilter };
        if (dialog.ShowDialog(this) == true) ProfileFileAction(() => _viewModel.Preview.Data.Import(dialog.FileName));
    }

    private void ExportProfile_Click(object sender, RoutedEventArgs e)
    {
        PreviewProfileViewModel data = _viewModel.Preview.Data;
        if (data.Report is null) return;
        string name = data.Name.Trim().Length > 0 ? data.Name.Trim() : data.SelectedChoice?.Profile?.Name ?? PreviewProfileViewModel.RandomTitle;
        var dialog = new SaveFileDialog { Title = "Export the data profile", Filter = ProfileFilter, FileName = $"{data.Report}.{name}.json" };
        if (dialog.ShowDialog(this) == true) ProfileFileAction(() => data.Export(dialog.FileName));
    }

    private const string ProfileFilter = "Data profiles (*.json)|*.json|All files (*.*)|*.*";

    /// <summary>Runs a profile action that reads or writes a file; a failure is shown, not thrown.</summary>
    private void ProfileFileAction(Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            MessageBox.Show(this, ex.Message, Title, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void ProfileFileAction(Func<bool> action) => ProfileFileAction(() => { action(); });

    private void KeepRenderedRows_Click(object sender, RoutedEventArgs e)
    {
        PreviewProfileViewModel data = _viewModel.Preview.Data;
        if (data.SelectedDataSet is { } dataSet) data.KeepRenderedRows(dataSet);
    }

    /// <summary>
    /// Column headers as plain text (a header string would lose its first underscore to the access-key rule), with the
    /// field's type as a tooltip.
    /// </summary>
    private void PreviewDataGrid_AutoGeneratingColumn(object? sender, DataGridAutoGeneratingColumnEventArgs e)
    {
        // The fields the design shown reads come first; the others are dimmed (another design may read them).
        DataSetEditor? editor = _viewModel.Preview.Data.SelectedDataSet;
        string? type = editor?.TypeOf(e.PropertyName);
        bool used = editor?.IsUsed(e.PropertyName) == true;
        var header = new TextBlock { Text = e.PropertyName, ToolTip = $"{type}, {(used ? "used" : "not used")} by the design shown" };
        if (!used)
        {
            header.Foreground = (Brush)FindResource("FgMutedBrush");
            header.FontStyle = FontStyles.Italic;
        }
        e.Column.Header = header;
    }

    private void SavePreviewPdf_Click(object sender, RoutedEventArgs e)
    {
        DesignViewModel design = _viewModel.Design;
        var dialog = new SaveFileDialog
        {
            Title = "Save the preview as PDF",
            Filter = "PDF (*.pdf)|*.pdf",
            FileName = $"{design.Report?.Name}.{design.SelectedDesign?.Name}.pdf",
        };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            _viewModel.Preview.SavePdf(dialog.FileName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, ex.Message, Title, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    /// <summary>Two star-sized rows or columns split as <paramref name="share"/> and the rest; out of range keeps the XAML split.</summary>
    private static void Share(DefinitionBase first, DefinitionBase second, double share)
    {
        if (share is not (> 0.02 and < 0.98)) return;
        if (first is RowDefinition r1 && second is RowDefinition r2)
        {
            r1.Height = new GridLength(share, GridUnitType.Star);
            r2.Height = new GridLength(1 - share, GridUnitType.Star);
        }
        else if (first is ColumnDefinition c1 && second is ColumnDefinition c2)
        {
            c1.Width = new GridLength(share, GridUnitType.Star);
            c2.Width = new GridLength(1 - share, GridUnitType.Star);
        }
    }

    private static double ShareOf(double first, double second, double fallback) =>
        first + second > 0 ? Math.Round(first / (first + second), 3) : fallback;

    private void BrowsePackagesFolder_Click(object sender, RoutedEventArgs e) =>
        BrowseFolder("PackagesLocalDirectory (the folder holding every package)", _viewModel.Explorer.PackagesFolder, folder => _viewModel.Explorer.PackagesFolder = folder);

    private void BrowseOwnModelsFolder_Click(object sender, RoutedEventArgs e) =>
        BrowseFolder("The folder of your own packages", _viewModel.Explorer.OwnModelsFolder, folder => _viewModel.Explorer.OwnModelsFolder = folder);

    private void BrowseReferenceFolder_Click(object sender, RoutedEventArgs e) =>
        BrowseFolder("Microsoft's PackagesLocalDirectory", _viewModel.Explorer.ReferenceFolders.Split(';')[0].Trim(), folder => _viewModel.Explorer.ReferenceFolders = folder);

    private async void BrowseFolder(string title, string current, Action<string> choose)
    {
        var dialog = new OpenFolderDialog { Title = title, InitialDirectory = current };
        if (dialog.ShowDialog(this) != true) return;

        choose(dialog.FolderName);
        await _viewModel.Explorer.LoadAsync();
    }

    /// <summary>Another environment chosen: its reports are listed. Not while the window is set up from the settings.</summary>
    private async void SourceBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded) await _viewModel.Explorer.LoadAsync();
    }

    private void OutlineTree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        // An item node selects the item, a group node the group; the page and band nodes select that part, a section
        // node shows the section.
        DesignViewModel design = _viewModel.Design;
        if (e.NewValue is OutlineNode { Item: { } item } && design.SelectedItem?.Element != item.Element) design.SelectedItem = item;
        else if (e.NewValue is OutlineNode { Part: { } part, Section: var of } && (design.SelectedPart, design.SectionIndex) != (part, of)) design.SelectPart(part, of);
        else if (e.NewValue is OutlineNode { Group: { } group } && design.SelectedGroup != group) design.SelectedGroup = group;
        else if (e.NewValue is OutlineNode { Item: null, Part: null, Group: null, Section: var shown } && shown != design.SectionIndex) design.ShowSection(shown);
        else return;                                       // selected on the design: in view already
        DesignSurfaceControl.ShowSelection();
    }

    /// <summary>A right click selects the node under the pointer first (one of the items selected keeps them all): the design's menu acts on it.</summary>
    private void OutlineTree_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (RowAt(e.OriginalSource) is not { DataContext: OutlineNode node } row) return;
        if (node.Item is { } item && _viewModel.Design.SelectedItems.Any(i => i.Element == item.Element)) return;
        row.IsSelected = true;
        row.Focus();
    }

    // No menu beside the nodes, nor on a section's (nothing is selected there).
    private void OutlineTree_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (RowAt(e.OriginalSource) is { DataContext: OutlineNode node } && (node.Item is not null || node.Part is not null || node.Group is not null))
            OpenDesignMenu(e, onDesign: false);
        else e.Handled = true;
    }

    /// <summary>
    /// Ctrl+click puts an item in or out of the selection, Shift+click adds the items from the one selected to it (in the
    /// same container); a plain click selects the item alone, as the tree does.
    /// </summary>
    private void OutlineTree_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (RowAt(e.OriginalSource) is not { DataContext: OutlineNode { Item: { } item } } || OnExpander(e.OriginalSource)) return;
        DesignViewModel design = _viewModel.Design;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) design.Select(item, ItemSelection.Toggle);
        else if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) design.Select(item, ItemSelection.Range);
        else
        {
            if (design.SelectedItems.Count > 1) design.Select(item);      // the tree's own selection may stay: alone all the same
            return;
        }
        e.Handled = true;
        OutlineTree.Focus();
    }

    private static bool OnExpander(object source)
    {
        for (DependencyObject? at = source as DependencyObject; at is not null and not TreeViewItem; at = VisualTreeHelper.GetParent(at))
            if (at is ToggleButton) return true;
        return false;
    }

    private void DataTree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        _viewModel.Design.SelectedData = e.NewValue as DataNode;
    }

    /// <summary>A right click selects the row under the pointer first: the menu acts on it.</summary>
    private void DataTree_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (RowAt(e.OriginalSource) is { } row) row.IsSelected = true;
    }

    private static TreeViewItem? RowAt(object source)
    {
        for (DependencyObject? at = source as DependencyObject; at is not null and not TreeView; at = VisualTreeHelper.GetParent(at))
            if (at is TreeViewItem row) return row;
        return null;
    }

    // A dataset dropped on the design: its table's fields are asked once the drag is over (a dialog shown inside the
    // drop would hold the drag source's DoDragDrop open).
    private void Design_TableRequested(object? sender, TableDraft draft)
    {
        if (AsksWhatToAdd) Ask(new TableWindow(new TableDraftViewModel(_viewModel.Design, draft)));
    }

    // An item picked in Add that shows data or another report: what, is asked once the list has closed.
    private void Design_ItemRequested(object? sender, ItemDraft draft)
    {
        if (AsksWhatToAdd) Ask(new ItemWindow(new ItemDraftViewModel(_viewModel.Design, draft)));
    }

    private void Ask(Window dialog) => Dispatcher.BeginInvoke(() =>
    {
        dialog.Owner = this;
        if (dialog.ShowDialog() == true) ShowAdded();
    });

    // What was added is scrolled into view, once the design has its new size.
    internal void ShowAdded() => Dispatcher.BeginInvoke(DesignSurfaceControl.ShowSelection, DispatcherPriority.Loaded);

    /// <summary>Opens the dialog of what is added; not in a capture, which answers it itself.</summary>
    internal bool AsksWhatToAdd { get; set; } = true;

    // A field, parameter or dataset pressed in the report data, and where: a move past the system's drag distance drags it.
    private (DataNode Node, Point Start)? _dataPress;

    private void DataTree_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _dataPress = RowAt(e.OriginalSource)?.DataContext is DataNode node && (node.Kind is DataNodeKind.Field or DataNodeKind.Parameter || node.IsDataSet)
            ? (node, e.GetPosition(DataTree))
            : null;
    }

    /// <summary>Drags the field, parameter or dataset pressed onto the design (the surface shows where it lands, and drops it).</summary>
    private void DataTree_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_dataPress is not { } press || e.LeftButton != MouseButtonState.Pressed) return;
        Vector moved = e.GetPosition(DataTree) - press.Start;
        if (Math.Abs(moved.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(moved.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        _dataPress = null;
        DragDrop.DoDragDrop(DataTree, new DataObject(typeof(DataNode), press.Node), DragDropEffects.Copy);
    }

    /// <summary>Restore of the dataset selected (or of the field's), and of every dataset; nothing without a report.</summary>
    private void DataTree_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        DesignViewModel design = _viewModel.Design;
        if (design.Report is null || design.ReportFile is null)
        {
            e.Handled = true;
            return;
        }
        string? dataSet = design.SelectedDataSetName;
        RestoreDataSetItem.Visibility = dataSet is null ? Visibility.Collapsed : Visibility.Visible;
        RestoreDataSetItem.Header = $"Restore {dataSet}...";
        RestoreDataSetItem.IsEnabled = RestoreAllItem.IsEnabled = design.CanChangeReport;
        RestoreAllItem.Header = "Restore all datasets...";
        bool parameter = design.SelectedData is { Kind: DataNodeKind.Parameter } node && design.ParameterProperties(node.Name) is not null;
        ParameterItem.Visibility = RemoveParameterItem.Visibility = parameter ? Visibility.Visible : Visibility.Collapsed;
        ParameterItem.Header = parameter ? $"Properties of {design.SelectedData!.Name}..." : string.Empty;
        RemoveParameterItem.Header = parameter ? $"Remove {design.SelectedData!.Name}..." : string.Empty;
        RemoveDataSetItem.Visibility = RestoreDataSetItem.Visibility;
        RemoveDataSetItem.Header = $"Remove {dataSet}...";
        ParameterItem.IsEnabled = design.CanChangeReport;
        AddDataSetItem.IsEnabled = RemoveDataSetItem.IsEnabled = AddParameterItem.IsEnabled = RemoveParameterItem.IsEnabled = design.CanChangeReport && design.SaveBlocker is null;
    }

    private async void NewReport_Click(object sender, RoutedEventArgs e)
    {
        NewReportViewModel report = await _viewModel.CreateNewReportAsync();
        if (new NewReportWindow(report) { Owner = this }.ShowDialog() == true && report.Created is { } created) await _viewModel.ShowCreatedAsync(created, report.Notice);
    }

    private async void AddDataSet_Click(object sender, RoutedEventArgs e)
    {
        DesignViewModel design = _viewModel.Design;
        if (!FinishEdits()) return;
        NewDataSetViewModel dataSet = design.CreateNewDataSet();
        if (new NewDataSetWindow(dataSet) { Owner = this }.ShowDialog() == true) await ConfirmAsync("Add a dataset", design.ComputeAddDataSetAsync(dataSet.ToDataSet()));
    }

    private async void RemoveDataSet_Click(object sender, RoutedEventArgs e)
    {
        DesignViewModel design = _viewModel.Design;
        if (design.SelectedDataSetName is not { } dataSet || !FinishEdits()) return;
        if (design.WhyDataSetStays(dataSet) is { } reason)
            MessageBox.Show(this, $"{dataSet} is not removed: {reason}", "Remove a dataset", MessageBoxButton.OK, MessageBoxImage.Information);
        else
            await ConfirmAsync("Remove a dataset", design.ComputeRemoveDataSetAsync(dataSet));
    }

    private void AddParameter_Click(object sender, RoutedEventArgs e)
    {
        if (FinishEdits()) new ParameterWindow(_viewModel.Design, _viewModel.Design.CreateNewParameter()) { Owner = this }.ShowDialog();
    }

    private async void RemoveParameter_Click(object sender, RoutedEventArgs e)
    {
        DesignViewModel design = _viewModel.Design;
        if (design.SelectedData is not { Kind: DataNodeKind.Parameter } node || !FinishEdits()) return;
        const string Title = "Remove a parameter";
        if (design.WhyParameterStays(node.Name) is { } reason)
        {
            MessageBox.Show(this, $"{node.Name} is not removed: {reason}", Title, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (MessageBox.Show(this, $"Remove the parameter {node.Name} from {design.Report?.Name}? It is written into the report at once.", Title, MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        if (!await design.RemoveParameterAsync(node.Name)) MessageBox.Show(this, design.Status, Title, MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private void ParameterProperties_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel.Design.SelectedData is { Kind: DataNodeKind.Parameter } node) ShowParameter(node.Name);
    }

    /// <summary>
    /// The properties of the report parameter named, changed in a dialog and written into the AxReport file (edits not
    /// saved are saved first). The outcome is in the status bar.
    /// </summary>
    private void ShowParameter(string name)
    {
        DesignViewModel design = _viewModel.Design;
        if (design.ParameterProperties(name) is not { } parameter || design.SaveBlocker is null && !FinishEdits()) return;
        new ParameterWindow(design, parameter) { Owner = this }.ShowDialog();
    }

    private async void RestoreDataSet_Click(object sender, RoutedEventArgs e) => await RestoreAsync(_viewModel.Design.SelectedDataSetName);

    private async void RestoreAll_Click(object sender, RoutedEventArgs e) => await RestoreAsync(null);

    /// <summary>
    /// The designer's Restore of one dataset (null: all): the changes computed by the engine, shown, and written into
    /// the AxReport file when confirmed. Edits not saved are saved first (as for Deploy).
    /// </summary>
    private async Task RestoreAsync(string? dataSet)
    {
        DesignViewModel design = _viewModel.Design;
        if (design.Report is null || design.SaveBlocker is null && !FinishEdits()) return;
        await ConfirmAsync("Restore", design.ComputeRestoreAsync(dataSet));
    }

    // What the engine computed for a restore, a dataset added or removed: shown, written when confirmed.
    private async Task ConfirmAsync(string title, Task<RestoreResponse?> computing)
    {
        DesignViewModel design = _viewModel.Design;
        if (await computing is not { } computed || design.Report is not { } report) return;
        if (!computed.Succeeded)
        {
            MessageBox.Show(this, design.Status + Environment.NewLine + Environment.NewLine + string.Join(Environment.NewLine, computed.Messages.Take(15)),
                            title, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (new RestoreWindow(report.Name, computed, design.SaveBlocker) { Owner = this }.ShowDialog() != true) return;
        await design.SaveRestoreAsync(computed);
    }

    /// <summary>A row selected by a search step or on the design scrolls into view: its own line, not its whole branch.</summary>
    private void TreeItem_Selected(object sender, RoutedEventArgs e)
    {
        if (!ReferenceEquals(sender, e.OriginalSource) || sender is not TreeViewItem item) return;
        if (item.Template?.FindName("PART_Header", item) is FrameworkElement header) header.BringIntoView();
        else item.BringIntoView();
    }

    // Escape nothing else took (a drag, a box being typed in, an open list): nothing selected any more.
    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && Keyboard.FocusedElement is not TextBoxBase { IsReadOnly: false }) e.Handled = _viewModel.Design.ClearSelection();
    }

    /// <summary>
    /// Ctrl+F: the search bar of the Outline or Report data tab, whichever is shown. Ctrl+S saves the design; Ctrl+Z and
    /// Ctrl+Y (Ctrl+Shift+Z) undo and redo its edits, except in a box being typed in, which undoes its own typing. On the
    /// design or the outline, Ctrl+C, Ctrl+X and Ctrl+V copy, cut and paste the items selected.
    /// </summary>
    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers is not (ModifierKeys.Control or (ModifierKeys.Control | ModifierKeys.Shift))) return;
        bool shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        bool typing = Keyboard.FocusedElement is TextBoxBase { IsReadOnly: false };
        switch (e.Key)
        {
            case Key.F when !shift:
                (LeftTabs.SelectedIndex == 1 ? DataSearchBar : OutlineSearchBar).FocusBox();
                break;
            case Key.S when !shift:
                _ = SaveDesignAsync();
                break;
            case Key.Z when !typing:
                if (shift) _viewModel.Design.Redo(); else _viewModel.Design.Undo();
                break;
            case Key.Y when !typing && !shift:
                _viewModel.Design.Redo();
                break;
            case Key.C or Key.X or Key.V when !shift && (DesignSurfaceControl.IsKeyboardFocusWithin || OutlineTree.IsKeyboardFocusWithin):
                if (e.Key == Key.V) PasteItems(null);
                else CopyItems(cut: e.Key == Key.X);
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    // The design chosen in the toolbar; the edits kept instead (the question answered No), the box goes back to the design shown.
    private void DesignBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        DesignViewModel design = _viewModel.Design;
        if (DesignBox.SelectedItem is not AxReportDesignEntry chosen || chosen == design.SelectedDesign) return;
        design.SelectedDesign = chosen;
        if (chosen != design.SelectedDesign) DesignBox.SetCurrentValue(Selector.SelectedItemProperty, design.SelectedDesign);
    }

    // The list is a menu: the kind picked is added, then the list is empty again.
    private void AddItem_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (AddItemBox.SelectedItem is not string kind) return;
        AddItemBox.SelectedIndex = -1;
        if (_viewModel.Design.AddItem(kind) is null) ShowAdded();
        DesignSurfaceControl.Focus();
    }

    private void RemoveItem_Click(object sender, RoutedEventArgs e) => _viewModel.Design.RemoveSelected();

    private void MergeCells_Click(object sender, RoutedEventArgs e) => _viewModel.Design.MergeCells();

    private void SplitCells_Click(object sender, RoutedEventArgs e) => _viewModel.Design.SplitCells();

    // The piece added is typed at once: its value is the one edited, in the box opened for it.
    private void AddText_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: string what } || _viewModel.Design.AddText(newParagraph: what == "Paragraph", html: what == "Html") is not null) return;
        EditExpressionToggle.IsChecked = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => ExpressionBox.Focus());
    }

    private void SplitText_Click(object sender, RoutedEventArgs e) =>
        _viewModel.Design.SplitText(ExpressionBox.SelectionStart, ExpressionBox.SelectionLength);

    /// <summary>
    /// The design's menu, for the item right-clicked: the tablix commands when it is a body cell, each insert labelled
    /// inside or outside the group its row (column) is in, and the groups around it (add, delete, properties); Remove
    /// item otherwise.
    /// </summary>
    private void DesignSurface_ContextMenuOpening(object sender, ContextMenuEventArgs e) => OpenDesignMenu(e, onDesign: true);

    // The menu for what is selected, on the design (Paste then goes to the pointer) or in the outline (as Ctrl+V).
    private void OpenDesignMenu(ContextMenuEventArgs e, bool onDesign)
    {
        DesignViewModel design = _viewModel.Design;
        _menuOnDesign = onDesign;
        bool any = design.SelectedItem is not null;
        TablixGroup? group = design.SelectedGroup;
        TablixLines? lines = design.SelectedLines;
        TablixAxis? only = group?.Axis ?? lines?.Axis;       // a group, rows or columns selected: the commands of that direction
        bool canPaste = only is null && design.Document is not null && ReportItemsClip.Parse(ClipboardText()) is not null;
        bool part = design.SelectedPart is not null;
        if (design.Document is null || !any && !canPaste && !part && only is null)
        {
            e.Handled = true;           // nothing under the pointer, nothing to paste: no menu
            return;
        }

        // On the page or a band: the page header and footer added or removed.
        PageHeaderMenu.Visibility = PageFooterMenu.Visibility = part ? Visibility.Visible : Visibility.Collapsed;
        BandSeparator.Visibility = part && canPaste ? Visibility.Visible : Visibility.Collapsed;      // nothing else above it
        bool header = design.BandOf(DesignPart.PageHeader) is not null, footer = design.BandOf(DesignPart.PageFooter) is not null;
        PageHeaderMenu.Header = header ? "Remove page header" : "Add page header";
        PageFooterMenu.Header = footer ? "Remove page footer" : "Add page footer";

        // On a cell: both directions; on rows or columns: theirs; on a group: its own, without its first row's or column's commands.
        bool cell = (any || only is not null) && design.SelectedCell is not null;
        foreach (Control item in new Control[] { SelectMenu, InsertRowMenu, InsertColumnMenu, DeleteRowItem, DeleteColumnItem, GroupSeparator, AddGroupMenu, AddTotalMenu, AddTotalColumnMenu, DeleteGroupMenu, GroupPropertiesMenu })
            item.Visibility = cell ? Visibility.Visible : Visibility.Collapsed;
        if (only is { } axis)
        {
            (axis == TablixAxis.Row ? InsertColumnMenu : InsertRowMenu).Visibility = Visibility.Collapsed;
            (axis == TablixAxis.Row ? DeleteColumnItem : DeleteRowItem).Visibility = Visibility.Collapsed;
        }
        if (group is not null) DeleteRowItem.Visibility = DeleteColumnItem.Visibility = SelectMenu.Visibility = Visibility.Collapsed;
        DeleteRowItem.Header = lines is { Members.Count: > 1 } ? $"Delete {lines.Members.Count} rows" : "Delete row";
        DeleteColumnItem.Header = lines is { Members.Count: > 1 } ? $"Delete {lines.Members.Count} columns" : "Delete column";
        FillSelectMenu(design);
        foreach (Control item in AddGroupMenu.Items.OfType<Control>())
            item.Visibility = only is null || item.Tag is string tag && tag.StartsWith(only + ",", StringComparison.Ordinal) ? Visibility.Visible : Visibility.Collapsed;
        MergeCellsMenu.Visibility = design.CanMergeCells ? Visibility.Visible : Visibility.Collapsed;
        MergeCellsMenu.Header = $"Merge {design.SelectedItems.Count} cells";
        SplitCellsMenu.Visibility = design.CanSplitCells ? Visibility.Visible : Visibility.Collapsed;
        AddTextMenu.Visibility = design.CanAddText ? Visibility.Visible : Visibility.Collapsed;
        ImageFileMenu.Visibility = design.CanSetImageFile ? Visibility.Visible : Visibility.Collapsed;
        RemoveItemMenu.Visibility = CutItemMenu.Visibility = any && !cell ? Visibility.Visible : Visibility.Collapsed;
        RemoveItemMenu.Header = design.SelectedItems.Count > 1 ? $"Remove {design.SelectedItems.Count} items" : $"Remove {design.SelectedItem?.Name}";
        ClipboardSeparator.Visibility = CopyItemMenu.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        PasteItemMenu.Visibility = canPaste ? Visibility.Visible : Visibility.Collapsed;
        PasteItemMenu.Header = cell && design.SelectedItem is { Kind: not "Rectangle" } inCell ? $"Paste in place of {inCell.Name}" : onDesign ? "Paste here" : "Paste";
        FillArrangeMenu(any && !cell ? design.SelectedItems.Count : 0);
        if (!cell) return;

        string? rowGroup = design.SelectedCellGroup(TablixAxis.Row), columnGroup = design.SelectedCellGroup(TablixAxis.Column);
        SetGroupHeaders(rowGroup, RowAboveItem, RowBelowItem, RowOutsideAboveItem, RowOutsideBelowItem, "above", "below");
        SetGroupHeaders(columnGroup, ColumnLeftItem, ColumnRightItem, ColumnOutsideLeftItem, ColumnOutsideRightItem, "left", "right");

        TotalBeforeItem.Header = $"Before the group {rowGroup}";
        TotalAfterItem.Header = $"After the group {rowGroup}";
        AddTotalMenu.Visibility = rowGroup is null ? Visibility.Collapsed : Visibility.Visible;
        TotalLeftItem.Header = $"Left of the group {columnGroup}";
        TotalRightItem.Header = $"Right of the group {columnGroup}";
        AddTotalColumnMenu.Visibility = columnGroup is null ? Visibility.Collapsed : Visibility.Visible;
        DeleteRowGroupItem.Header = $"Row group {rowGroup} (its rows kept)";
        DeleteRowGroupWithRowsItem.Header = $"Row group {rowGroup} and its rows";
        DeleteColumnGroupItem.Header = $"Column group {columnGroup} (its columns kept)";
        DeleteColumnGroupWithColumnsItem.Header = $"Column group {columnGroup} and its columns";
        DeleteRowGroupItem.Visibility = DeleteRowGroupWithRowsItem.Visibility = rowGroup is null ? Visibility.Collapsed : Visibility.Visible;
        DeleteColumnGroupItem.Visibility = DeleteColumnGroupWithColumnsItem.Visibility = columnGroup is null ? Visibility.Collapsed : Visibility.Visible;
        DeleteGroupMenu.Visibility = rowGroup is null && columnGroup is null ? Visibility.Collapsed : Visibility.Visible;

        GroupPropertiesMenu.Items.Clear();
        foreach (TablixGroupRef around in group is null ? design.SelectedCellGroups() : [])      // a group selected shows its own already
        {
            var item = new MenuItem { Header = $"{around.Axis} group {around.Name}", Tag = around.Name };
            item.Click += GroupProperties_Click;
            GroupPropertiesMenu.Items.Add(item);
        }
        GroupPropertiesMenu.Visibility = GroupPropertiesMenu.Items.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    // Select: from a cell, its row or column, or the items of all its cells (what a click and a double-click on a bar
    // do); from rows or columns, the items of their cells.
    private void FillSelectMenu(DesignViewModel design)
    {
        SelectMenu.Items.Clear();
        void Add(string header, Action select)
        {
            var item = new MenuItem { Header = header };
            item.Click += (_, _) => select();
            SelectMenu.Items.Add(item);
        }
        if (design.SelectedLines is not null) Add("The cells of " + design.SelectedLines.Title, design.SelectCellsOfLines);
        else if (design.SelectedCell is { } cell)
            foreach ((TablixAxis axis, string line, int at) in new[] { (TablixAxis.Row, "row", cell.Row), (TablixAxis.Column, "column", cell.Column) })
            {
                Add($"{char.ToUpperInvariant(line[0])}{line[1..]} {at + 1}", () => design.SelectLines(cell.Tablix, axis, at, at));
                Add($"The cells of {line} {at + 1}", () => design.SelectTablixBands(cell.Tablix, axis, at, at));
            }
    }

    // The picture of a file, embedded in the report, in the image selected.
    private void ImageFile_Click(object sender, RoutedEventArgs e)
    {
        if (PictureDialog.Ask(this) is { } path) _viewModel.Design.SetImageFile(path);
    }

    // Copy, cut and paste of the items selected: their RDL goes on the clipboard as text (ReportItemsClip), so another
    // window of the tool pastes it too.
    private void CopyItems_Click(object sender, RoutedEventArgs e) => CopyItems(cut: false);

    private void CutItems_Click(object sender, RoutedEventArgs e) => CopyItems(cut: true);

    private void PasteItems_Click(object sender, RoutedEventArgs e) => PasteItems(_menuOnDesign ? DesignSurfaceControl.ContextPoint : null);

    private bool _menuOnDesign = true;                     // the design's menu was opened there, not in the outline

    // Arrange: align, size alike, space evenly (on the item clicked last), order; each offered from the items it needs.
    private void FillArrangeMenu(int selected)
    {
        ArrangeMenu.Visibility = selected > 0 ? Visibility.Visible : Visibility.Collapsed;
        ArrangeMenu.Items.Clear();
        if (selected == 0) return;
        foreach (Arrangement how in Enum.GetValues<Arrangement>())
        {
            if (how is Arrangement.SameWidth or Arrangement.SpaceAcross or Arrangement.BringToFront) ArrangeMenu.Items.Add(new Separator());
            var item = new MenuItem { Header = DesignViewModel.Describe(how), Tag = how, IsEnabled = selected >= DesignViewModel.Needs(how) };
            item.Click += (_, _) => _viewModel.Design.Arrange(how);
            ArrangeMenu.Items.Add(item);
        }
    }

    // Add page header / Remove page header (footer likewise): removed with its items, refused while another item reads one.
    private void BandMenu_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: string tag } || !Enum.TryParse(tag, out DesignPart band)) return;
        DesignViewModel design = _viewModel.Design;
        if (design.BandOf(band) is not null) design.RemoveBand(band);
        else design.AddBand(band);
    }

    private void CopyItems(bool cut)
    {
        DesignViewModel design = _viewModel.Design;
        if ((cut ? design.CutSelection() : design.CopySelection()) is not { } text) return;
        try
        {
            Clipboard.SetDataObject(text, copy: true);
        }
        catch (ExternalException ex)
        {
            MessageBox.Show(this, $"The clipboard could not be written: {ex.Message}" + (cut ? " The items were removed: Undo brings them back." : string.Empty),
                            Title, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void PasteItems(Point? at)
    {
        _viewModel.Design.Paste(ClipboardText(), at?.X, at?.Y);
        DesignSurfaceControl.Focus();
    }

    private static string? ClipboardText()
    {
        try
        {
            return Clipboard.ContainsText() ? Clipboard.GetText() : null;
        }
        catch (ExternalException)
        {
            return null;                                   // held by another program: nothing to paste now
        }
    }

    /// <summary>Add group: the dialog for a row or column group around the selected cell's group or beside it (Tag <c>Row|Column,Parent|Before|After</c>).</summary>
    private void AddGroup_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: string tag } || ParseGroupCommand(tag) is not { } command) return;
        (TablixAxis axis, GroupPlacement placement) = command;
        if (_viewModel.Design.NewGroupDraft(axis, placement) is not { } draft)
        {
            MessageBox.Show(this, "This tablix's members do not match its body: its groups cannot be edited here.", Title, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        new GroupWindow(_viewModel.Design, draft) { Owner = this }.ShowDialog();
    }

    /// <summary>Add total row or column: beside the group selected, or the one around the cell (Tag <c>Row|Column,Before|After</c>).</summary>
    private async void AddTotal_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: string tag }) return;
        string[] parts = tag.Split(',');
        await _viewModel.Design.AddTablixTotalAsync(parts[0] == "Row" ? TablixAxis.Row : TablixAxis.Column, before: parts[1] == "Before");
    }

    /// <summary>Delete group: the row or column group around the selected cell, alone or with its rows (Tag <c>Row|Column,Alone|With</c>).</summary>
    private void DeleteGroup_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: string tag }) return;
        string[] parts = tag.Split(',');
        _viewModel.Design.DeleteTablixGroup(parts[0] == "Row" ? TablixAxis.Row : TablixAxis.Column, withRows: parts[1] == "With");
    }

    /// <summary>Group properties: a group around the selected cell (Tag: its name) selected, its properties in the panel.</summary>
    private void GroupProperties_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: string group } || !_viewModel.Design.SelectGroup(group)) return;
        LeftTabs.SelectedIndex = 0;
        DetailTabs.SelectedIndex = 0;
    }

    /// <summary><c>Row|Column,Parent|Before|After</c> (the menu's tags and the <c>--group</c> capture switch), extra parts ignored.</summary>
    internal static (TablixAxis Axis, GroupPlacement Placement)? ParseGroupCommand(string command)
    {
        string[] parts = command.Split(',', StringSplitOptions.TrimEntries);
        if (parts.Length < 2 || !Enum.TryParse(parts[0], ignoreCase: true, out TablixAxis axis) || !Enum.TryParse(parts[1], ignoreCase: true, out GroupPlacement placement))
            return null;
        return (axis, placement);
    }

    private static void SetGroupHeaders(string? group, MenuItem before, MenuItem after, MenuItem outsideBefore, MenuItem outsideAfter, string first, string second)
    {
        string Capital(string word) => char.ToUpperInvariant(word[0]) + word[1..];
        before.Header = group is null ? Capital(first) : $"Inside group ({group}) - {first}";
        after.Header = group is null ? Capital(second) : $"Inside group ({group}) - {second}";
        outsideBefore.Header = $"Outside group ({group}) - {first}";
        outsideAfter.Header = $"Outside group ({group}) - {second}";
        outsideBefore.Visibility = outsideAfter.Visibility = group is null ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>A tablix command of the design's menu, from its Tag: <c>Row|Column,Before|After,Inside|Outside</c> or <c>Row|Column,Delete</c>.</summary>
    private void TablixMenu_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: string tag }) RunTablixCommand(_viewModel.Design, tag);
    }

    /// <summary>Runs a tablix command (as the design's menu tags them) on the selected cell; why it was refused, or null.</summary>
    internal static string? RunTablixCommand(DesignViewModel design, string command)
    {
        string[] parts = command.Split(',', StringSplitOptions.TrimEntries);
        bool row = parts[0].Equals("Row", StringComparison.OrdinalIgnoreCase);
        if (parts.Length > 1 && parts[1].Equals("Delete", StringComparison.OrdinalIgnoreCase))
            return row ? design.DeleteTablixRow() : design.DeleteTablixColumn();
        bool after = parts.Length > 1 && parts[1].Equals("After", StringComparison.OrdinalIgnoreCase);
        bool outside = parts.Length > 2 && parts[2].Equals("Outside", StringComparison.OrdinalIgnoreCase);
        return row ? design.InsertTablixRow(after, outside) : design.InsertTablixColumn(after, outside);
    }

    private void Undo_Click(object sender, RoutedEventArgs e) => _viewModel.Design.Undo();

    private void Redo_Click(object sender, RoutedEventArgs e) => _viewModel.Design.Redo();

    private void Save_Click(object sender, RoutedEventArgs e) => _ = SaveDesignAsync();

    /// <summary>
    /// Saves the design shown: a property being typed is set first, and an expression edited but not applied is
    /// applied or left out as the user says. False when not saved (the reason is in the status bar).
    /// </summary>
    private async Task<bool> SaveDesignAsync() => FinishEdits() && await _viewModel.Design.SaveAsync();

    /// <summary>
    /// Before a save: a property being typed is set, and an expression edited but not applied is applied or left out
    /// as the user says. False when the user cancels or the expression cannot be applied.
    /// </summary>
    private bool FinishEdits()
    {
        DesignViewModel design = _viewModel.Design;
        if (Keyboard.FocusedElement is TextBox { DataContext: PropertyRow { IsEditable: true } row } box) SetProperty(box, row);
        if (!design.IsDraftChanged) return true;

        MessageBoxResult answer = MessageBox.Show(this, "The expression being edited is not applied. Apply it before saving?",
                                                  Title, MessageBoxButton.YesNoCancel, MessageBoxImage.Question, MessageBoxResult.Yes);
        if (answer == MessageBoxResult.Cancel) return false;
        return answer == MessageBoxResult.No || design.ApplyExpressionDraft() is null;
    }

    /// <summary>Asks for the name of a copy of the design shown, and writes it into the report.</summary>
    private void DuplicateDesign_Click(object sender, RoutedEventArgs e)
    {
        DesignViewModel design = _viewModel.Design;
        if (!design.CanDuplicateDesign || !FinishEdits()) return;
        new DuplicateDesignWindow(new DuplicateDesignViewModel(design)) { Owner = this }.ShowDialog();
    }

    /// <summary>
    /// Deploys the report shown after the user agrees to what it replaces; edits are saved first. A failure shows the
    /// generator's and the deployer's messages (the status bar has the first).
    /// </summary>
    private async void Deploy_Click(object sender, RoutedEventArgs e)
    {
        DesignViewModel design = _viewModel.Design;
        if (design.SaveBlocker is null && !FinishEdits()) return;
        if (design.DeployQuestion() is not { } question
            || MessageBox.Show(this, question, "Deploy", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;

        DeployResponse? response = await design.DeployAsync();
        if (response is { Succeeded: false })
        {
            const int Shown = 15;
            string messages = string.Join(Environment.NewLine, response.Messages.Take(Shown)) +
                              (response.Messages.Count > Shown ? $"{Environment.NewLine}... and {response.Messages.Count - Shown} more" : string.Empty);
            MessageBox.Show(this, $"{design.Status}{Environment.NewLine}{Environment.NewLine}{messages}", "Deploy",
                            MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async Task SaveThenCloseAsync()
    {
        if (!await SaveDesignAsync()) return;
        _closeWithoutAsking = true;
        Close();
    }

    // Properties panel: an editable row is set by Enter or by leaving its box; Esc puts the value back.
    private void PropertyBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not TextBox { DataContext: PropertyRow { IsEditable: true } row } box) return;
        if (e.Key == Key.Enter)
        {
            SetProperty(box, row, box);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            box.Text = row.Value;
            box.SelectAll();
            e.Handled = true;
        }
    }

    private void PropertyBox_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender is TextBox { DataContext: PropertyRow { IsEditable: true } row } box) SetProperty(box, row, e.NewFocus);
    }

    // A row with a list: Enter, a pick or leaving it sets it, Esc puts it back (an open list takes both keys itself).
    private void PropertyList_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not ComboBox { DataContext: PropertyRow row, IsDropDownOpen: false } list) return;
        if (e.Key == Key.Enter) SetProperty(list, row, list);
        else if (e.Key == Key.Escape) list.Text = row.Value;
        else return;
        e.Handled = true;
    }

    private void PropertyList_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender is ComboBox { DataContext: PropertyRow row, IsKeyboardFocusWithin: false, IsDropDownOpen: false } list) SetProperty(list, row, e.NewFocus);
    }

    private void PropertyList_DropDownClosed(object? sender, EventArgs e)
    {
        if (sender is ComboBox { DataContext: PropertyRow row } list) SetProperty(list, row, list);
    }

    // Sets the row to its box's text. The edit rebuilds the panel, whose boxes are new ones: the focus goes on to the
    // row it was on its way to (Tab, a click), or stays on this one.
    private void SetProperty(Control box, PropertyRow row, object? focus = null)
    {
        string text = box is ComboBox list ? list.Text : ((TextBox)box).Text;
        if (_settingProperty || text == row.Value) return;
        DesignViewModel design = _viewModel.Design;
        int index = design.Properties.IndexOf(row), count = design.Properties.Count;
        int next = focus is FrameworkElement { DataContext: PropertyRow to } ? design.Properties.IndexOf(to) : -1;
        _settingProperty = true;                          // the edit rebuilds the panel: its box loses the focus meanwhile
        try
        {
            if (design.EditProperty(row, text) is not null)      // refused: the reason is in the status bar
            {
                if (box is ComboBox refused) refused.Text = row.Value;
                else ((TextBox)box).Text = row.Value;
                return;
            }
        }
        finally
        {
            _settingProperty = false;
        }
        // Rows added by the edit (a sort's direction) come right after this one: Tab goes to them, a click further down
        // to the row clicked.
        if (next >= 0) FocusProperty(next > index + 1 ? next + design.Properties.Count - count : next);
    }

    // The cross of a list's entry: what was being typed in the row is dropped (its box loses the focus with the row).
    private void PropertyRemove_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: PropertyRow { CanRemove: true } row } button) return;
        if (button.Parent is Panel panel)
            foreach (Control box in panel.Children.OfType<Control>())
                if (box is ComboBox list) list.Text = row.Value;
                else if (box is TextBox text) text.Text = row.Value;
        if (row.Remove is { } remove) remove();
        else _viewModel.Design.EditProperty(row, string.Empty);
    }

    private void FocusProperty(int index) => Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
    {
        if (PropertyList.ItemContainerGenerator.ContainerFromIndex(index) is not { } row) return;
        if (VisualTreeHelper.GetChildrenCount(row) == 0 || VisualTreeHelper.GetChild(row, 0) is not Panel panel) return;
        Control? box = panel.Children.OfType<Control>().FirstOrDefault(c => c.IsVisible && c is ComboBox or TextBox { IsReadOnly: false });
        box?.Focus();
        if (box is TextBox text) text.SelectAll();
    });

    // Expression editor.
    private void ApplyExpression_Click(object sender, RoutedEventArgs e) => _viewModel.Design.ApplyExpressionDraft();

    private void CancelExpression_Click(object sender, RoutedEventArgs e) => _viewModel.Design.ResetExpressionDraft();

    private void ExpressionBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control)
        {
            _viewModel.Design.ApplyExpressionDraft();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape && _viewModel.Design.IsDraftChanged)
        {
            _viewModel.Design.ResetExpressionDraft();
            e.Handled = true;
        }
    }

    /// <summary>A field or parameter chosen in its list goes in at the caret; the list is cleared for the next one.</summary>
    private void InsertChoice_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is not ComboBox list || e.AddedItems.Count == 0 || e.AddedItems[0] is not string text) return;
        InsertInExpression(text);
        list.SelectedIndex = -1;
    }

    private void InsertLabel_Click(object sender, RoutedEventArgs e) => InsertLabel();

    private void LabelIdBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F4) FindLabel();
        else if (e.Key == Key.Enter) InsertLabel();
        else return;
        e.Handled = true;
    }

    private void FindLabel_Click(object sender, RoutedEventArgs e) => FindLabel();

    /// <summary>Find labels, starting from what the Label box holds; the label picked goes into the box (Insert puts it in).</summary>
    private void FindLabel()
    {
        DesignViewModel design = _viewModel.Design;
        if (string.IsNullOrEmpty(design.PackagesFolder))
        {
            MessageBox.Show(this, "Set the packages folder first: the labels are searched in its label files.", "Find labels");
            return;
        }
        var finder = new LabelFinderWindow(design.CreateLabelFinder(LabelIdBox.Text.Trim())) { Owner = this };
        if (finder.ShowDialog() != true || finder.Picked is null) return;
        LabelIdBox.Text = finder.Picked;
        LabelIdBox.Focus();
        LabelIdBox.CaretIndex = LabelIdBox.Text.Length;
    }

    // The list keeps its width, but leaves the expression room when the window or the properties take it.
    private void ExpressionPane_SizeChanged(object sender, SizeChangedEventArgs e) =>
        ExpressionListColumn.MaxWidth = Math.Max(ExpressionListColumn.MinWidth, e.NewSize.Width - ExpressionTextColumn.MinWidth - 5);

    // The slots by group (Text, Font, Paragraph, Style, Border...), as the pane lists them.
    private void ExpressionList_Loaded(object sender, RoutedEventArgs e)
    {
        if (ExpressionList.ItemsSource is { } source && System.Windows.Data.CollectionViewSource.GetDefaultView(source) is { } view
            && view.GroupDescriptions.Count == 0)
            view.GroupDescriptions.Add(new System.Windows.Data.PropertyGroupDescription(nameof(ExpressionSlot.Group)));
    }

    // The slot kept from the item before may sit far down the list: shown.
    private void ExpressionList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ExpressionList.SelectedItem is { } slot) ExpressionList.ScrollIntoView(slot);
    }

    // The reference is built when the editor first opens (it reads Visual Studio's help texts).
    private void EditExpressionToggle_Checked(object sender, RoutedEventArgs e)
    {
        ShowReferenceColumn(true);
        _ = _viewModel.Design.Reference.LoadAsync();
        _viewModel.Design.PrefetchLabelFiles();
    }

    private void EditExpressionToggle_Unchecked(object sender, RoutedEventArgs e) => ShowReferenceColumn(false);

    private const double ReferenceMinWidth = 220;

    private double _referenceWidth = new AppSettings().ReferenceWidth;

    // The width chosen, also when a narrow window shows less.
    private double ReferenceWidth => ReferenceColumn.Width.Value > 0 ? ReferenceColumn.Width.Value : _referenceWidth;

    /// <summary>Gives the reference its width beside the expression, or takes it back; the width chosen is kept meanwhile.</summary>
    private void ShowReferenceColumn(bool visible)
    {
        _referenceWidth = ReferenceWidth;
        ReferenceSplitterColumn.Width = new GridLength(visible ? 5 : 0);
        ReferenceColumn.MinWidth = visible ? ReferenceMinWidth : 0;
        ReferenceColumn.Width = new GridLength(visible ? _referenceWidth : 0);
    }

    // The reference keeps its width, but leaves the expression room when the window or the panes beside take it.
    private void ExpressionEditor_SizeChanged(object sender, SizeChangedEventArgs e) =>
        ReferenceColumn.MaxWidth = Math.Max(ReferenceMinWidth, e.NewSize.Width - ExpressionBoxColumn.MinWidth - 5);

    // The category kept from another item may have moved in the list: shown.
    private void ReferenceCategories_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is ListBox { SelectedItem: { } category } list) list.ScrollIntoView(category);
    }

    private void InsertReference_Click(object sender, RoutedEventArgs e) => InsertReference();

    private void ReferenceItem_DoubleClick(object sender, MouseButtonEventArgs e) => InsertReference();

    private void ReferenceItems_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        InsertReference();
        e.Handled = true;
    }

    private void InsertReference()
    {
        if (_viewModel.Design.Reference.SelectedItem is not { } item) return;
        (ExpressionBox.Text, int caret) = item.InsertInto(ExpressionBox.Text, ExpressionBox.SelectionStart, ExpressionBox.SelectionLength);
        ExpressionBox.CaretIndex = caret;
        ExpressionBox.Focus();
    }

    private void InsertLabel()
    {
        string id = LabelId();
        if (id.Length > 0) InsertInExpression("Labels!" + id);
    }

    /// <summary>The label id typed shows its text in the label language beside it (the last lookup wins).</summary>
    private async void LabelIdBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        int version = ++_labelLookups;
        string id = LabelId();
        string? text = id.Length < 3 ? null : await _viewModel.Design.LabelTextAsync(id);
        if (version != _labelLookups) return;
        LabelTextPreview.Text = id.Length < 3 ? string.Empty : text ?? "(no such label)";
    }

    private string LabelId()
    {
        string id = LabelIdBox.Text.Trim();
        return id.Length == 0 || id.StartsWith('@') ? id : "@" + id;
    }

    /// <summary>Puts <paramref name="text"/> at the caret of the expression box (over its selection); an empty expression gets its "=".</summary>
    private void InsertInExpression(string text)
    {
        if (ExpressionBox.Text.Length == 0) text = "=" + text;
        ExpressionBox.SelectedText = text;
        ExpressionBox.CaretIndex = ExpressionBox.SelectionStart + text.Length;
        ExpressionBox.Focus();
    }

    /// <summary>The window closes without asking about edits not saved (the <c>--capture</c> switch: they are dropped).</summary>
    public void CloseWithoutAsking() => _closeWithoutAsking = true;

    /// <summary>The expression editor open (the <c>--edit-expression</c> capture switch).</summary>
    public Task ShowExpressionEditorAsync()
    {
        EditExpressionToggle.IsChecked = true;
        return _viewModel.Design.Reference.LoadAsync();
    }

    /// <summary>The Report data tab in front (the <c>--find-data</c> capture switch).</summary>
    public void ShowDataTab() => LeftTabs.SelectedIndex = 1;

    /// <summary>The target a drag from the report data would show (the <c>--drop-hover</c> capture switch).</summary>
    public void ShowDropTarget(DataDrop? drop) => DesignSurfaceControl.ShowDropTarget(drop);

    private async void PackagesFolderBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        ((TextBox)sender).GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
        await _viewModel.Explorer.LoadAsync();
    }
}
