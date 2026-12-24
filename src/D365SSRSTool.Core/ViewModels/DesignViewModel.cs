using System.Collections.ObjectModel;
using System.Globalization;
using System.Xml;
using CommunityToolkit.Mvvm.ComponentModel;
using D365KnowledgeBase.Labels;
using D365KnowledgeBase.Reports;
using D365SSRSTool.Core.Catalog;
using D365SSRSTool.Core.Design;
using WpfKit.Search;
using WpfKit.Status;

namespace D365SSRSTool.Core.ViewModels;

/// <summary>
/// The design pane, read-only: the report opened from the explorer, its precision designs, and for the design shown
/// its layout, outline, report data (with where each field and parameter is used), the selected item's properties
/// and expressions, and the two display toggles.
/// </summary>
public sealed partial class DesignViewModel : ObservableObject
{
    private const int MaxXmlLength = 200_000;

    private static readonly IReadOnlySet<XmlElement> NoElements = new HashSet<XmlElement>();

    private readonly LabelTextService _labels;
    private readonly Dictionary<XmlElement, OutlineNode> _outlineByElement = [];
    private List<RdlExpressionUse> _uses = [];
    // The label texts read so far for PackagesFolder and LabelLanguage (null: no such label), UI thread only. The
    // surface never reads a label file: RefreshLabelsAsync reads those of the design shown in the background.
    private readonly Dictionary<string, string?> _labelTexts = new(StringComparer.OrdinalIgnoreCase);
    private int _labelsVersion;
    private bool _labelsRead;                      // a first read is done for PackagesFolder and LabelLanguage
    private int _openVersion;
    private OutlineNode? _selectedNode;
    private string _packagesFolder = string.Empty;
    private AxReportFile? _file;
    private AxReportDesignEntry? _selectedDesign;
    private readonly Dictionary<string, string> _dataSetNames = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DataNode> _fieldNodes = new(StringComparer.OrdinalIgnoreCase);       // "DataSet!Field"
    private readonly Dictionary<string, DataNode> _parameterNodes = new(StringComparer.OrdinalIgnoreCase);
    private string? _onlyDataSet;
    private string? _preferredExpression;          // the property path of the expression the user last chose
    private bool _fillingExpressions;

    public DesignViewModel(ActivityTracker? activities = null) : this(new LabelTextService(), activities)
    {
    }

    public DesignViewModel(LabelTextService labels, ActivityTracker? activities = null)
    {
        _labels = labels;
        Activities = activities ?? new ActivityTracker();
        Reference = new ExpressionReferenceViewModel { OfReport = ReportCategories, Links = LinkCategory };
        OutlineSearch = new TreeSearch<OutlineNode>(() => Outline, n => n.Children, n => n.Parent, OutlineTexts);
        DataSearch = new TreeSearch<DataNode>(() => Data, n => n.Children, n => n.Parent,
                                              n => n.Kind == DataNodeKind.Folder ? [n.Name, n.Detail] : [n.Name]);
    }

    /// <summary>What the app is busy with (shared with the other panes): reading a report, the label files of a language.</summary>
    public ActivityTracker Activities { get; }

    /// <summary>The outline's search bar: an item is found by its name, its type or its text (labels as text when shown).</summary>
    public TreeSearch<OutlineNode> OutlineSearch { get; }

    /// <summary>The report data's search bar: by field or parameter name, or by a dataset's name or query.</summary>
    public TreeSearch<DataNode> DataSearch { get; }

    /// <summary>The PackagesLocalDirectory labels are read from; set by the main view model.</summary>
    public string PackagesFolder
    {
        get => _packagesFolder;
        set
        {
            if (string.Equals(_packagesFolder, value, StringComparison.OrdinalIgnoreCase)) return;
            _packagesFolder = value;
            ForgetLabels();                                     // the labels of another folder
            if (ShowLabelText) _ = RefreshLabelsAsync();
        }
    }

    [ObservableProperty]
    public partial ReportEntry? Report { get; private set; }

    /// <summary>The report's file as read when it was opened: designs, datasets, parameters. Null while reading.</summary>
    public AxReportFile? ReportFile => _file;

    public ObservableCollection<AxReportDesignEntry> Designs { get; } = [];

    /// <summary>
    /// The design shown. Choosing another while the shown one has edits not saved asks first (<see cref="CanLeave"/>);
    /// kept, nothing changes and no change is told: a list that shows it puts its own choice back.
    /// </summary>
    public AxReportDesignEntry? SelectedDesign
    {
        get => _selectedDesign;
        set
        {
            if (value == _selectedDesign) return;
            if (value is not null && _selectedDesign is not null && !CanLeave()) return;
            OnPropertyChanging();
            _selectedDesign = value;
            OnSelectedDesignChanged(value);              // before the change is told: what listens reads the design built
            OnPropertyChanged();
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanDuplicateDesign))]
    public partial RdlDocument? Document { get; private set; }

    [ObservableProperty]
    public partial DesignLayout? Layout { get; private set; }

    /// <summary>Shown instead of the surface: why there is nothing to draw (no report, no precision design, not XML).</summary>
    [ObservableProperty]
    public partial string? Message { get; private set; } = "Select a report in the list.";

    [ObservableProperty]
    public partial string Status { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsLoading { get; private set; }

    public ObservableCollection<OutlineNode> Outline { get; } = [];

    public ObservableCollection<DataNode> Data { get; } = [];

    private static readonly IReadOnlyDictionary<string, IReadOnlySet<string>> NoFields = new Dictionary<string, IReadOnlySet<string>>();

    /// <summary>The fields the design shown reads, by dataset (names in any case): the "(n)" counts of the Report data tab.</summary>
    public IReadOnlyDictionary<string, IReadOnlySet<string>> UsedFields { get; private set; } = NoFields;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRemoveSelection))]
    public partial RdlReportItem? SelectedItem { get; set; }

    public ObservableCollection<PropertyRow> Properties { get; } = [];

    [ObservableProperty]
    public partial string SelectedXml { get; private set; } = string.Empty;

    /// <summary>The expressions of the selected item, in document order.</summary>
    public ObservableCollection<RdlExpressionUse> SelectedExpressions { get; } = [];

    [ObservableProperty]
    public partial RdlExpressionUse? SelectedExpression { get; set; }

    /// <summary>The references of <see cref="SelectedExpression"/>, each with the dataset a field reads: <c>Fields!Qty.Value  (Lines)</c>.</summary>
    public ObservableCollection<string> SelectedReferences { get; } = [];

    /// <summary>The field or parameter selected in the report data panel; the items using it are <see cref="Highlighted"/>.</summary>
    [ObservableProperty]
    public partial DataNode? SelectedData { get; set; }

    [ObservableProperty]
    public partial IReadOnlySet<XmlElement> Highlighted { get; private set; } = NoElements;

    /// <summary>Label-only expressions (<c>=Labels!@SYS7149</c>) show their text in <see cref="LabelLanguage"/>.</summary>
    [ObservableProperty]
    public partial bool ShowLabelText { get; set; }

    /// <summary>Expressions show their text rather than «Expr».</summary>
    [ObservableProperty]
    public partial bool ShowExpressions { get; set; }

    [ObservableProperty]
    public partial string LabelLanguage { get; set; } = LabelLanguages.Base;

    public IReadOnlyList<LabelLanguage> Languages => LabelLanguages.Common;

    /// <summary>1 = 100 %.</summary>
    [ObservableProperty]
    public partial double Zoom { get; set; } = 1;

    /// <summary>Changes whenever what <see cref="DisplayText"/> returns may have changed: the surface redraws.</summary>
    [ObservableProperty]
    public partial int DisplayVersion { get; private set; }

    /// <summary>
    /// The design shown differs from its file: the preview renders <see cref="Document"/> as it is now, not the file. Follows
    /// the edits (<see cref="History"/>); cleared by a save, or when another design or report is shown.
    /// </summary>
    [ObservableProperty]
    public partial bool HasUnsavedChanges { get; private set; }

    /// <summary>Records an edit made to <see cref="Document"/> outside the history: the surface draws it, the preview renders it.</summary>
    public void MarkEdited()
    {
        if (Document is null) return;
        HasUnsavedChanges = true;
        DisplayVersion++;
    }

    /// <summary>The design's RDL as it is now, edits included; null when no design is shown.</summary>
    public string? CurrentDesignText() => Document?.Xml.OuterXml;

    /// <summary>What the surface shows for a value: the text, «Expr», the expression, or the label text.</summary>
    public string DisplayText(string value) =>
        RdlExpression.DisplayText(value, ShowExpressions, ShowLabelText && _labelsRead ? LabelTextRead : null);

    private string? LabelTextRead(string labelId) => _labelTexts.TryGetValue(labelId, out string? text) ? text : null;

    /// <summary>Reads the report's designs and shows its first precision design. Null clears the pane.</summary>
    public async Task OpenAsync(ReportEntry? report)
    {
        int version = ++_openVersion;
        SelectedDesign = null;                 // first: what follows the design never sees the new report with the old design
        Report = report;
        _file = null;
        _savedTexts.Clear();
        SaveBlocker = null;
        Clear();
        Designs.Clear();
        if (report is null)
        {
            Message = "Select a report in the list.";
            return;
        }

        IsLoading = true;
        Message = $"Reading {report.Name}...";
        using ActivityTracker.Activity activity = Activities.Begin($"Reading {report.Name}...");
        try
        {
            FileStamp stamp = FileStamp.Of(report.FilePath);          // before reading: a change while reading is a change
            AxReportFile file = await Task.Run(() => AxReportFile.Read(report.FilePath));
            if (version != _openVersion) return;                       // another report was opened meanwhile
            _file = file;
            _fileStamp = stamp;
            SaveBlocker = WhyNotSaved(report);

            foreach (AxReportDesignEntry design in file.Designs.Where(d => d.IsPrecisionDesign)) Designs.Add(design);
            if (Designs.Count == 0)
            {
                Message = file.Designs.Count == 0
                    ? $"{report.Name} has no design."
                    : $"{report.Name} has only auto designs ({string.Join(", ", file.Designs.Select(d => d.Name))}): nothing to draw.";
                return;
            }
            SelectedDesign = Designs[0];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or XmlException)
        {
            if (version == _openVersion) Message = $"Could not read {report.FilePath}: {ex.Message}";
        }
        finally
        {
            if (version == _openVersion) IsLoading = false;
        }
    }

    private void OnSelectedDesignChanged(AxReportDesignEntry? value)
    {
        Clear();
        if (value is null) return;

        // As saved by this tool since the report was opened, else as read.
        string text = _savedTexts.TryGetValue(value.Name, out string? saved) ? saved : value.Text;
        if (string.IsNullOrWhiteSpace(text))
        {
            Message = $"The design {value.Name} is empty.";
            return;
        }
        if (!RdlDocument.TryParse(text, out RdlDocument document, out string error))
        {
            Message = $"The design {value.Name} is not well-formed XML: {error}";
            return;
        }

        IReadOnlyList<RdlSection> sections = document.Sections;
        if (sections.Count == 0)
        {
            Message = $"The design {value.Name} uses an RDL namespace this tool does not know: {document.NamespaceUri}";
            return;
        }

        _openedText = text;
        Document = document;
        Layout = DesignLayout.Build(sections[0]);
        _uses = document.Expressions().ToList();
        BuildOutline(document);
        BuildData(document);
        OutlineSearch.TreeChanged();
        DataSearch.TreeChanged();
        Message = null;
        if (ShowLabelText) _ = RefreshLabelsAsync();   // the labels of this design not read yet

        int items = document.AllItems().Count();
        Status = $"{Report?.Name} / {value.Name}: RDL {(int)document.Version}, {items} items, {_uses.Count} expressions"
                 + (sections.Count > 1 ? $", {sections.Count} sections (the one selected in the outline is shown)" : string.Empty) + ".";
    }

    partial void OnSelectedItemChanged(RdlReportItem? value)
    {
        if (_selectingMany) return;                      // SetSelection shows the selection it set
        if (value is not null) ShowSectionOf(value.Element);
        if (value is not null) ClearOtherThanItems();
        _selection = value is null ? [] : [value];
        ShowSelectionPanels();
        OnPropertyChanged(nameof(SelectedItems));
    }

    private void ShowItem(RdlReportItem? value)
    {
        Properties.Clear();
        SelectedExpressions.Clear();
        SelectedExpression = null;
        SelectedXml = string.Empty;
        FillSlots([]);

        if (_selectedNode is not null) _selectedNode.IsSelected = false;
        _selectedNode = null;
        if (value is null)
        {
            if (SelectedPart is { } part) ShowPart(part);
            else if (SelectedGroup is { } group) ShowGroup(group);
            else if (SelectedLines is { } lines) ShowLines(lines);
            return;
        }
        SelectNode(value.Element);

        if (_selection.Count > 1)
        {
            // Several items: what they share, each row set on all of them; the expressions are those of one item.
            foreach (PropertyRow row in SharedRows(_selection)) Properties.Add(row);
            FillSlots(SlotCatalog.Shared(_selection));
            string all = string.Join(Environment.NewLine + Environment.NewLine, _selection.Select(i => i.Element.OuterXml));
            SelectedXml = all.Length <= MaxXmlLength ? all : all[..MaxXmlLength] + $"{Environment.NewLine}... ({all.Length:N0} characters, cut)";
            return;
        }
        foreach (PropertyRow row in DescribeItem(value)) Properties.Add(row);
        foreach (RdlExpressionUse use in _uses.Where(u => u.Owner?.Element == value.Element)) SelectedExpressions.Add(use);
        // The expression of the same property as the one last chosen, when the item has one (its Hidden, its value...).
        SelectedExpression = SelectedExpressions.FirstOrDefault(u => u.Property == _preferredExpression) ?? SelectedExpressions.FirstOrDefault();
        FillSlots(ItemSlots(value));

        string xml = value.Element.OuterXml;
        SelectedXml = xml.Length <= MaxXmlLength ? xml : xml[..MaxXmlLength] + $"{Environment.NewLine}... ({xml.Length:N0} characters, cut)";
    }

    // The outline marks the node of an item or a group (its member's element), its branch open.
    private void SelectNode(XmlElement element)
    {
        if (!_outlineByElement.TryGetValue(element, out OutlineNode? node)) return;
        _selectedNode = node;
        for (OutlineNode? parent = node.Parent; parent is not null; parent = parent.Parent) parent.IsExpanded = true;
        node.IsSelected = true;
    }

    partial void OnSelectedExpressionChanged(RdlExpressionUse? value)
    {
        if (!_fillingExpressions && value is not null) _preferredExpression = value.Property;
        SelectedReferences.Clear();
        FillExpressionEditor(value);
        if (value is null) return;
        FollowExpression(value);
        foreach (RdlReference reference in value.References)
        {
            string? dataSet = reference.Collection == "Fields" ? DataSetFor(value, reference) : null;
            string scope = reference.Scope is null ? string.Empty : $", scope \"{reference.Scope}\"";
            SelectedReferences.Add(dataSet is null && scope.Length == 0 ? reference.ToString() : $"{reference}  ({dataSet ?? "dataset unknown"}{scope})");
        }
    }

    partial void OnSelectedDataChanged(DataNode? value)
    {
        OnPropertyChanged(nameof(SelectedDataSetName));
        Highlighted = value is null || value.Kind == DataNodeKind.Folder
            ? NoElements
            : value.Items.Select(i => i.Element).ToHashSet();
    }

    partial void OnShowExpressionsChanged(bool value)
    {
        OutlineSearch.TreeChanged();                    // the items are found by what they show
        DisplayVersion++;
    }

    partial void OnShowLabelTextChanged(bool value)
    {
        OutlineSearch.TreeChanged();                    // label text found or not, from now on
        _ = RefreshLabelsAsync();
    }

    partial void OnLabelLanguageChanged(string value)
    {
        ForgetLabels();
        _ = RefreshLabelsAsync();
    }

    /// <summary>
    /// Reads the texts of the design's labels the surface does not have yet, then redraws: only their label files are
    /// read (SYS, 10 MB, in under a second), in the background. Labels show as «Expr» (or their expression) until the
    /// first read in a language is done. Runs when the toggle, the language, the folder or the design changes.
    /// </summary>
    public async Task RefreshLabelsAsync()
    {
        if (!ShowLabelText || string.IsNullOrEmpty(PackagesFolder))
        {
            DisplayVersion++;
            return;
        }

        int version = _labelsVersion;
        string language = LabelLanguage;
        List<string> missing = LabelIdsOfDesign().Where(id => !_labelTexts.ContainsKey(id)).ToList();
        if (missing.Count == 0 && _labelsRead)
        {
            DisplayVersion++;
            return;
        }

        using ActivityTracker.Activity activity =
            Activities.Begin($"Reading the labels of the design ({language}): label text shows on the design when done...");
        Status = $"Reading the labels of the design ({language})...";
        try
        {
            IReadOnlyDictionary<string, string?> texts = await _labels.ReadAsync(PackagesFolder, language, missing);
            if (version != _labelsVersion) return;      // another folder or language since: its own refresh draws
            foreach (KeyValuePair<string, string?> text in texts) _labelTexts[text.Key] = text.Value;
            _labelsRead = true;
            Status = $"Label text shown in {language}.";
            OutlineSearch.TreeChanged();                // the items are found by their label text too
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or XmlException)
        {
            Status = $"Could not read the label files: {ex.Message}";
        }
        DisplayVersion++;
    }

    private void ForgetLabels()
    {
        _labelsVersion++;
        _labelTexts.Clear();
        _labelsRead = false;
    }

    /// <summary>The labels the design names: label-only expressions (<c>=Labels!@SYS7149</c>) and labels inside longer ones.</summary>
    private HashSet<string> LabelIdsOfDesign()
    {
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (RdlExpressionUse use in _uses)
        {
            if (RdlExpression.TryGetLabelOnly(use.Text, out string? id) && id is not null) ids.Add(id);
            foreach (RdlReference reference in use.References)
                if (reference.Collection == "Labels") ids.Add(reference.Name);
        }
        return ids;
    }

    private void Clear()
    {
        SelectedItem = null;
        ClearOtherThanItems();
        _outlineItems = [];
        _outlineParts = [];
        _partNodes.Clear();
        SelectedData = null;
        Document = null;
        Layout = null;
        SectionIndex = 0;
        _uses = [];
        Outline.Clear();
        _outlineByElement.Clear();
        Data.Clear();
        _dataSetNames.Clear();
        _onlyDataSet = null;
        UsedFields = NoFields;
        HasUnsavedChanges = false;
        History.Clear();
        _fieldNodes.Clear();
        _parameterNodes.Clear();
        OutlineSearch.TreeChanged();
        DataSearch.TreeChanged();
        Status = string.Empty;
    }

    private void BuildOutline(RdlDocument document)
    {
        _outlineItems = OutlineItems(document);
        _outlineParts = PartsOf(document);
        _partNodes.Clear();
        IReadOnlyList<RdlSection> sections = document.Sections;
        for (int s = 0; s < sections.Count; s++)
        {
            OutlineNode? sectionNode = sections.Count > 1 ? new OutlineNode($"Section {s + 1}", null, null) { IsExpanded = s == SectionIndex, Section = s } : null;
            if (sectionNode is not null) Outline.Add(sectionNode);
            if (sections[s].Page is not null) AddPartNode(new OutlineNode("Page", null, sectionNode) { Part = DesignPart.Page, Section = s }, sectionNode);

            foreach (RdlArea area in new[] { RdlArea.PageHeader, RdlArea.Body, RdlArea.PageFooter })
            {
                List<RdlReportItem> items = sections[s].Items.Where(i => i.Area == area).ToList();
                bool present = area switch
                {
                    RdlArea.PageHeader => sections[s].PageHeader is not null,
                    RdlArea.PageFooter => sections[s].PageFooter is not null,
                    _ => true,
                };
                if (!present) continue;

                var band = new OutlineNode(new LayoutBand(area, default).Title, null, sectionNode) { IsExpanded = true, Part = PartOf(area), Section = s };
                foreach (RdlReportItem item in items) band.Children.Add(ItemNode(item, band));
                AddPartNode(band, sectionNode);
            }
        }
    }

    private IEnumerable<string?> OutlineTexts(OutlineNode node)
    {
        yield return node.Title;
        if (node.Group is { } group) yield return group.Kind;
        if (node.Item is not { } item) yield break;
        yield return item.Kind;
        if (item.Kind != "Textbox") yield break;
        // What the design shows, not every expression: nearly all of them name the report's datasets (where a field is
        // used is the Report data tab's job). Label text when shown, plain text, the expression when expressions show.
        foreach (RdlTextRun run in item.TextRuns)
        {
            string shown = DisplayText(run.Value);
            if (shown != RdlExpression.Placeholder) yield return shown;
        }
    }

    private OutlineNode ItemNode(RdlReportItem item, OutlineNode parent)
    {
        var node = new OutlineNode(item.Name, item, parent);
        _outlineByElement[item.Element] = node;
        if (item.AsTablix() is { } tablix) AddTablixNodes(item, tablix, node);
        // What the groups hold is under them; the rest (a rectangle's items, a tablix's corner) under the item.
        foreach (RdlReportItem child in item.Children)
            if (!_outlineByElement.ContainsKey(child.Element)) node.Children.Add(ItemNode(child, node));
        return node;
    }

    // A tablix's rows from top to bottom, then its column groups: a group is a node holding the groups inside it, its
    // headers and the items of its rows. A cell in no row group goes under its column's group, else under the tablix.
    private void AddTablixNodes(RdlReportItem item, RdlTablix tablix, OutlineNode node)
    {
        var columnNodes = new List<OutlineNode>();         // of each body column: its group's node, or the tablix's
        var columnGroups = new List<OutlineNode>();
        IReadOnlyList<IReadOnlyList<RdlTablixCell>> rows = tablix.Rows;
        int row = 0;

        OutlineNode GroupNode(TablixAxis axis, RdlTablixMember member, OutlineNode parent) =>
            _outlineByElement[member.Element] = new OutlineNode(member.GroupName!, null, parent) { Group = new TablixGroup(item, axis, member) };

        void Walk(TablixAxis axis, IReadOnlyList<RdlTablixMember> members, OutlineNode parent)
        {
            foreach (RdlTablixMember member in members)
            {
                OutlineNode under = parent;
                if (!member.IsStatic)
                {
                    under = GroupNode(axis, member, parent);
                    if (axis == TablixAxis.Column && parent == node) columnGroups.Add(under);
                    else parent.Children.Add(under);
                }
                if (member.HeaderContent is { } header) under.Children.Add(ItemNode(header, under));
                if (!member.IsLeaf) Walk(axis, member.Children, under);
                else if (axis == TablixAxis.Column) columnNodes.Add(under);
                else if (row < rows.Count)
                {
                    foreach (RdlTablixCell cell in rows[row++])
                    {
                        if (cell.Content is not { } content) continue;
                        OutlineNode holder = under == node && cell.Column < columnNodes.Count ? columnNodes[cell.Column] : under;
                        holder.Children.Add(ItemNode(content, holder));
                    }
                }
            }
        }

        Walk(TablixAxis.Column, tablix.ColumnMembers, node);
        Walk(TablixAxis.Row, tablix.RowMembers, node);
        foreach (OutlineNode group in columnGroups) node.Children.Add(group);
    }

    // What the outline is built from, in document order: the items, and each tablix's groups as their nodes show them.
    private static List<(XmlElement Element, string Shown)> OutlineItems(RdlDocument document) =>
        [.. document.AllItems().SelectMany(i => new[] { (i.Element, string.Empty) }
            .Concat(i.Kind == "Tablix" ? TablixGroup.In(i).Select(g => (g.Member.Element, $"{g.Name} {g.Kind}")) : []))];

    private void BuildData(RdlDocument document)
    {
        Dictionary<string, DataNode> fields = _fieldNodes, parameters = _parameterNodes;

        void AddDataSet(string name, string? detail, IEnumerable<(string Name, string? Type, string? Caption)> dataSetFields)
        {
            var folder = new DataNode(DataNodeKind.Folder, name, detail, name);
            foreach ((string fieldName, string? type, string? caption) in dataSetFields)
            {
                var node = new DataNode(DataNodeKind.Field, fieldName, ShortType(type), name) { Parent = folder, Caption = caption };
                folder.Children.Add(node);
                fields[name + "!" + fieldName] = node;
            }
            Data.Add(folder);
            _dataSetNames[name] = name;
        }

        // The report element's datasets and parameters are what the build writes into every design. A design's own
        // RDL may hold an older copy of them, or none at all (designs after the first often have none): it is only
        // read when the report element has none, as for a design file read on its own.
        if (_file is { DataSets.Count: > 0 } file)
        {
            foreach (AxReportDataSetEntry dataSet in file.DataSets)
                AddDataSet(dataSet.Name, dataSet.Query, dataSet.Fields.Select(f => (f.Name, (string?)f.TypeName, (string?)f.Caption)));
        }
        else
        {
            foreach (RdlDataSet dataSet in document.DataSets)
                AddDataSet(dataSet.Name, dataSet.CommandText, dataSet.Fields.Select(f => (f.Name, (string?)f.TypeName, (string?)null)));
        }
        _onlyDataSet = _dataSetNames.Count == 1 ? _dataSetNames.Values.First() : null;

        var parameterFolder = new DataNode(DataNodeKind.Folder, "Parameters", null, null);
        IEnumerable<(string Name, string? Detail)> parameterList = _file is { Parameters.Count: > 0 } withParameters
            ? withParameters.Parameters.Select(p => (p.Name, (string?)(ShortType(p.TypeName) + (p.IsHidden ? ", hidden" : string.Empty))))
            : document.Parameters.Select(p => (p.Name, (string?)p.DataType));
        foreach ((string name, string? detail) in parameterList)
        {
            var node = new DataNode(DataNodeKind.Parameter, name, detail, null) { Parent = parameterFolder };
            parameterFolder.Children.Add(node);
            parameters[name] = node;
        }
        if (parameterFolder.Children.Count > 0) Data.Add(parameterFolder);
        ScopeReference(_onlyDataSet);

        if (Data.Count > 0) Data[0].IsExpanded = true;
        CountUses();
    }

    /// <summary>Which expressions read each field and parameter (the "(n)" of the report data), again after an edit.</summary>
    private void CountUses()
    {
        foreach (DataNode node in _fieldNodes.Values.Concat(_parameterNodes.Values)) node.Uses.Clear();
        foreach (RdlExpressionUse use in _uses)
        {
            foreach (RdlReference reference in use.References)
            {
                DataNode? node = null;
                if (reference.Collection == "Fields")
                {
                    if (DataSetFor(use, reference) is { } dataSet) _fieldNodes.TryGetValue(dataSet + "!" + reference.Name, out node);
                }
                else if (reference.Collection == "Parameters")
                {
                    _parameterNodes.TryGetValue(reference.Name, out node);
                }
                if (node is not null && (node.Uses.Count == 0 || node.Uses[^1] != use)) node.Uses.Add(use);
            }
        }
        foreach (DataNode node in _fieldNodes.Values.Concat(_parameterNodes.Values)) node.UsesChanged();

        UsedFields = Data.Where(f => f.Kind == DataNodeKind.Folder && f.DataSet is not null)
                         .ToDictionary(f => f.Name,
                                       f => (IReadOnlySet<string>)f.Children.Where(c => c.Uses.Count > 0).Select(c => c.Name)
                                                                     .ToHashSet(StringComparer.OrdinalIgnoreCase),
                                       StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The dataset a field reference reads: its scope when that names a dataset (the design's RDL may list none),
    /// else its scope or data region resolved in the design, else, unscoped outside any data region, the report's
    /// only dataset.
    /// </summary>
    private string? DataSetFor(RdlExpressionUse use, RdlReference reference)
    {
        if (reference.Scope is { } scope && _dataSetNames.TryGetValue(scope, out string? name)) return name;
        return use.DataSetFor(reference) ?? (reference.Scope is null ? _onlyDataSet : null);
    }

    private IEnumerable<PropertyRow> DescribeItem(RdlReportItem item)
    {
        const string General = "General", Text = "Text", Style = "Style";
        yield return new PropertyRow(General, "Kind", item.Kind);
        yield return new PropertyRow(General, "Name", item.Name);
        yield return new PropertyRow(General, "Area", new LayoutBand(item.Area, default).Title);

        bool inCell = Layout?.Find(item)?.InCell == true;
        if (inCell)
        {
            yield return new PropertyRow(General, "Position", "fills its tablix cell");
        }
        else
        {
            XmlElement element = item.Element;
            yield return new PropertyRow(General, "Top", item.Top ?? "0") { Owner = element, Path = "Top", IsSize = true };
            yield return new PropertyRow(General, "Left", item.Left ?? "0") { Owner = element, Path = "Left", IsSize = true };
            yield return new PropertyRow(General, "Width", item.Width ?? "") { Owner = element, Path = "Width", IsSize = true };
            yield return new PropertyRow(General, "Height", item.Height ?? "") { Owner = element, Path = "Height", IsSize = true };
        }
        if (item.ZIndex != 0) yield return new PropertyRow(General, "ZIndex", item.ZIndex.ToString(CultureInfo.InvariantCulture));

        string? dataSet = item.DataSetName;
        if (dataSet is not null)
        {
            yield return new PropertyRow(General, "Dataset", item.IsDataRegion ? dataSet : $"{dataSet} (from {DataRegionOf(item)?.Name})");
        }

        foreach (RdlTextRun run in item.TextRuns)
        {
            XmlElement? paragraph = run.Element.ParentNode?.ParentNode as XmlElement;      // TextRun < TextRuns < Paragraph
            yield return new PropertyRow(Text, $"Paragraph {run.Paragraph + 1}", run.Value)
                { Owner = run.Element, Path = "Value", AllowsExpression = true, RemoveWhenEmpty = false };
            yield return new PropertyRow(Text, "  Font", Font(run.Style));
            yield return new PropertyRow(Text, "  FontSize", run.Style.Raw("FontSize") ?? "")
                { Owner = run.Element, Path = "Style/FontSize", IsSize = true, AllowsExpression = true };
            yield return new PropertyRow(Text, "  FontWeight", run.Style.Raw("FontWeight") ?? "")
                { Owner = run.Element, Path = "Style/FontWeight", AllowsExpression = true };
            yield return new PropertyRow(Text, "  Color", run.Style.Raw("Color") ?? "")
                { Owner = run.Element, Path = "Style/Color", AllowsExpression = true };
            yield return new PropertyRow(Text, "  Format", run.Style.Raw("Format") ?? "")
                { Owner = run.Element, Path = "Style/Format", AllowsExpression = true };
            yield return new PropertyRow(Text, "  TextAlign", run.ParagraphStyle.Raw("TextAlign") ?? "")
                { Owner = paragraph, Path = paragraph is null ? null : "Style/TextAlign", AllowsExpression = true };
        }

        if (item.Kind == "Tablix" && item.AsTablix() is { } tablix)
        {
            yield return new PropertyRow("Tablix", "Columns", string.Join(", ", tablix.ColumnWidths));
            yield return new PropertyRow("Tablix", "Rows", string.Join(", ", tablix.RowHeights));
            if (Layout?.Tablixes.FirstOrDefault(t => t.Tablix.Element == item.Element) is { } layout)
            {
                for (int r = 0; r < layout.Rows.Count; r++) yield return new PropertyRow("Tablix", $"Row {r + 1}", layout.Rows[r].Groups + HiddenNote(tablix.RowLeaves, r));
                for (int c = 0; c < layout.Columns.Count; c++)
                    yield return new PropertyRow("Tablix", $"Column {c + 1}", layout.Columns[c].Groups + HiddenNote(tablix.ColumnLeaves, c));
            }
        }

        if (SelectedDataOwner() is { } owner && owner.Element == item.Element)
            foreach (PropertyRow row in SortRows(owner).Concat(FilterRows(owner))) yield return row;

        if (item.Kind == "Image")
            foreach (PropertyRow row in ImageRows(item)) yield return row;
        if (item.Kind == "Subreport" && item.Property("ReportName") is { } report)
            yield return new PropertyRow(item.Kind, "ReportName", report) { Owner = item.Element, Path = "ReportName", RemoveWhenEmpty = false };

        RdlStyle style = item.Style;
        foreach (string name in new[] { "BackgroundColor", "VerticalAlign", "PaddingLeft", "PaddingRight", "PaddingTop", "PaddingBottom" })
        {
            yield return new PropertyRow(Style, name, style.Raw(name) ?? "")
                { Owner = item.Element, Path = "Style/" + name, IsSize = name.StartsWith("Padding", StringComparison.Ordinal), AllowsExpression = true };
        }
        foreach (RdlSide side in Enum.GetValues<RdlSide>())
        {
            RdlBorder border = style.Border(side);
            if (border.IsVisible) yield return new PropertyRow(Style, $"Border {side}", border.ToString());
        }
    }

    // ", hidden: =Fields!..." after a tablix's row or column that has a condition: it is edited on the row itself (its bar).
    private static string HiddenNote(IReadOnlyList<RdlTablixMember> leaves, int index) =>
        index < leaves.Count && RdlItems.PathText(leaves[index].Element, "Visibility/Hidden") is { Length: > 0 } hidden ? $", hidden: {hidden}" : string.Empty;

    private static string Font(RdlStyle style)
    {
        var parts = new List<string> { style.FontFamily, style.FontSize };
        if (style.FontWeight != "Normal") parts.Add(style.FontWeight);
        if (style.FontStyle != "Normal") parts.Add(style.FontStyle);
        if (style.Color != "Black") parts.Add(style.Color);
        string font = string.Join(" ", parts);
        return style.IsExpression("Color") || style.IsExpression("FontWeight") || style.IsExpression("FontSize")
            ? font + " (some set by expressions)"
            : font;
    }

    private static RdlReportItem? DataRegionOf(RdlReportItem item)
    {
        for (RdlReportItem? current = item; current is not null; current = current.Parent)
        {
            if (current.IsDataRegion) return current;
        }
        return null;
    }

    private static string? ShortType(string? typeName) =>
        typeName is not null && typeName.StartsWith("System.", StringComparison.Ordinal) ? typeName["System.".Length..] : typeName;
}
