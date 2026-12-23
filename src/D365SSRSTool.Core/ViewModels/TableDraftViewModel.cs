using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using D365KnowledgeBase.Reports;
using D365SSRSTool.Core.Design;

namespace D365SSRSTool.Core.ViewModels;

/// <summary>A field of the new table's dialog: ticked or not, and its column (1, 2...) in the order the ticks came.</summary>
public sealed partial class TableFieldChoice : ObservableObject
{
    public TableFieldChoice(TableField field)
    {
        Field = field;
        HeaderText = field.Header;
    }

    public TableField Field { get; }

    public string Name => Field.Name;

    public string? Type => Field.Type;

    [ObservableProperty]
    private bool _isChecked;

    /// <summary>Its column, 1 first; 0 when not ticked.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Column))]
    private int _order;

    /// <summary>"1", "2"... as the dialog shows the column; empty when not ticked.</summary>
    public string Column => Order == 0 ? string.Empty : Order.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The header cell as it will read: the label's text with its id, the caption, or the name in words.</summary>
    [ObservableProperty]
    private string _headerText;
}

/// <summary>
/// The new table's dialog (<see cref="DesignViewModel.TableRequested"/>): its name and the fields it shows, ticked in
/// the order of their columns; <see cref="Add"/> puts it into the design (<see cref="DesignViewModel.AddTable"/>).
/// </summary>
public sealed partial class TableDraftViewModel : ObservableObject
{
    private readonly DesignViewModel _design;
    private readonly List<TableFieldChoice> _ticked = [];
    private TableDraft _draft;

    public TableDraftViewModel(DesignViewModel design, TableDraft draft)
    {
        _design = design;
        _draft = draft;
        Name = draft.Name;
        _dataSet = draft.DataSet;
        ListFields();
    }

    /// <summary>The datasets the table can read; the choice is shown when there are several (Table picked in Add).</summary>
    public IReadOnlyList<string> DataSets => _draft.DataSets;

    public bool CanChooseDataSet => DataSets.Count > 1;

    /// <summary>The dataset the table reads: another one lists its own fields, none ticked.</summary>
    [ObservableProperty]
    private string _dataSet;

    partial void OnDataSetChanged(string value)
    {
        _draft = _design.TableDraftOn(_draft, value);
        _ticked.Clear();
        Fields.Clear();
        ListFields();
        OnPropertyChanged(nameof(Where));
        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(Chosen));
    }

    private void ListFields()
    {
        foreach (TableField field in _draft.Fields)
        {
            var choice = new TableFieldChoice(field);
            choice.PropertyChanged += Choice_PropertyChanged;
            Fields.Add(choice);
        }
    }

    /// <summary>Where the table goes.</summary>
    public string Where => $"A table on {_draft.DataSet} in {_draft.Where}: a header row, then a row for each row of data. Tick its fields in the order of its columns.";

    public ObservableCollection<TableFieldChoice> Fields { get; } = [];

    [ObservableProperty]
    private string _name = string.Empty;

    /// <summary>Text a field's name or header must hold to be listed; empty: all are.</summary>
    [ObservableProperty]
    private string _filter = string.Empty;

    /// <summary>Whether <paramref name="choice"/> is listed under <see cref="Filter"/>; a ticked field always is.</summary>
    public bool Shows(TableFieldChoice choice) =>
        choice.IsChecked || Filter.Trim().Length == 0
        || choice.Name.Contains(Filter.Trim(), StringComparison.OrdinalIgnoreCase) || choice.HeaderText.Contains(Filter.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>Why the last <see cref="Add"/> was refused; null when it was not.</summary>
    [ObservableProperty]
    private string? _outcome;

    /// <summary>The ticked fields, in the order of their columns.</summary>
    public IReadOnlyList<string> Chosen => _ticked.Select(c => c.Name).ToList();

    /// <summary>How wide the table comes out, against the room left where it goes.</summary>
    public string Summary
    {
        get
        {
            if (_ticked.Count == 0) return "No field ticked yet.";
            double width = TableBuilder.Size(_ticked.Count).Width;
            string text = $"{_ticked.Count} column{(_ticked.Count == 1 ? "" : "s")}, {SizeText.Format(width, "in")} wide";
            return text + (width > _draft.Room + 1e-9 ? $": wider than the {SizeText.Format(_draft.Room, "in")} left in {_draft.Where}." : ".");
        }
    }

    /// <summary>Ticks every field listed (see <see cref="Filter"/>) not ticked yet, in the dataset's order after those ticked.</summary>
    [RelayCommand]
    private void All()
    {
        foreach (TableFieldChoice choice in Fields.Where(Shows).ToList()) choice.IsChecked = true;
    }

    [RelayCommand]
    private void None()
    {
        foreach (TableFieldChoice choice in _ticked.ToList()) choice.IsChecked = false;
    }

    /// <summary>Ticks the named fields in that order (the <c>--table-fields</c> capture switch); unknown names are ignored.</summary>
    public void Tick(IEnumerable<string> names)
    {
        foreach (string name in names)
            if (Fields.FirstOrDefault(f => f.Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase)) is { } choice) choice.IsChecked = true;
    }

    /// <summary>Adds the table as set; false, with <see cref="Outcome"/> saying why, when refused.</summary>
    public bool Add()
    {
        Outcome = _design.AddTable(_draft, Name, Chosen);
        return Outcome is null;
    }

    /// <summary>Shows the text of the label headers (<c>=Labels!@SYS7576</c>) in the design's label language.</summary>
    public async Task LoadHeaderTextsAsync()
    {
        var ids = new Dictionary<TableFieldChoice, string>();
        foreach (TableFieldChoice choice in Fields)
            if (RdlExpression.TryGetLabelOnly(choice.Field.Header, out string id)) ids[choice] = id;
        if (ids.Count == 0) return;
        IReadOnlyDictionary<string, string?> texts = await _design.LabelTextsAsync(ids.Values.ToList());
        foreach ((TableFieldChoice choice, string id) in ids)
            if (texts.TryGetValue(id, out string? text) && !string.IsNullOrEmpty(text)) choice.HeaderText = $"{text} ({id})";
    }

    private void Choice_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(TableFieldChoice.IsChecked) || sender is not TableFieldChoice choice) return;
        if (choice.IsChecked && !_ticked.Contains(choice)) _ticked.Add(choice);
        else if (!choice.IsChecked) _ticked.Remove(choice);
        foreach (TableFieldChoice field in Fields) field.Order = _ticked.IndexOf(field) + 1;
        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(Chosen));
    }
}
