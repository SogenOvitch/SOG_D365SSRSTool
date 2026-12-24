using System.Collections.ObjectModel;
using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using D365SSRSTool.Contracts;
using D365SSRSTool.Core.Preview;

namespace D365SSRSTool.Core.ViewModels;

/// <summary>What a new dataset reads, as the dialogs name it.</summary>
/// <param name="SourceType">As <see cref="NewDataSet.SourceType"/> takes it.</param>
public sealed record DataSetKind(string Name, string SourceType, string Hint)
{
    public static IReadOnlyList<DataSetKind> All { get; } =
    [
        new("Data provider class", NewDataSet.DataProvider, "The class and its table, as in SalesInvoiceDP.SalesInvoiceTmp: type part of the class's name to list them."),
        new("Query", NewDataSet.Query, "A query of the application: type part of its name. Its fields are read through the AOS, which has to be running."),
        new("Enum", NewDataSet.Enum, "The values of an enum (their name, number and label): type part of its name."),
    ];

    public override string ToString() => Name;
}

/// <summary>
/// The dataset asked for by the dialogs that add one: its kind, what it reads (proposed by the engine while it is typed)
/// and its name, which follows what it reads until it is typed.
/// </summary>
public sealed partial class NewDataSetViewModel : ObservableObject
{
    private static readonly Regex NamePattern = new("^[A-Za-z][A-Za-z0-9_]*$", RegexOptions.CultureInvariant);

    private readonly Func<SourcesRequest, CancellationToken, Task<SourcesResponse>>? _find;
    private readonly Func<string, bool> _isTaken;
    private string _suggested = string.Empty;
    private int _search;

    /// <param name="find">Lists what can be read; null: nothing is proposed.</param>
    /// <param name="isTaken">The report has a dataset of that name.</param>
    public NewDataSetViewModel(Func<SourcesRequest, CancellationToken, Task<SourcesResponse>>? find, Func<string, bool>? isTaken = null)
    {
        _find = find;
        _isTaken = isTaken ?? (_ => false);
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanFilter))]
    public partial DataSetKind Kind { get; set; } = DataSetKind.All[0];

    /// <summary>What it reads: <c>Class.Table</c>, a query or an enum.</summary>
    [ObservableProperty]
    public partial string Source { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Name { get; set; } = string.Empty;

    /// <summary>The report dialog lets the user change the query's ranges.</summary>
    [ObservableProperty]
    public partial bool DynamicFilters { get; set; }

    /// <summary>An enum has no query to filter.</summary>
    public bool CanFilter => Kind.SourceType != NewDataSet.Enum;

    /// <summary>What the engine found for the text typed.</summary>
    public ObservableCollection<string> Sources { get; } = [];

    /// <summary>What the list of sources is at: searching, nothing found, more than shown.</summary>
    [ObservableProperty]
    public partial string SearchNote { get; private set; } = string.Empty;

    /// <summary>Why the dataset cannot be added; null when it can.</summary>
    public string? Problem()
    {
        string source = Source.Trim(), name = Name.Trim();
        if (source.Length == 0) return "Choose what the dataset reads.";
        if (Kind.SourceType == NewDataSet.DataProvider && !Regex.IsMatch(source, @"^\w+\.\w+$"))
            return "A data provider class is given with its table: SalesInvoiceDP.SalesInvoiceTmp.";
        if (!NamePattern.IsMatch(name)) return "Give the dataset a name: a letter first, then letters, digits or _.";
        return _isTaken(name) ? $"The report has a dataset {name} already." : null;
    }

    public NewDataSet ToDataSet() => new() { Name = Name.Trim(), SourceType = Kind.SourceType, Source = Source.Trim(), DynamicFilters = CanFilter && DynamicFilters };

    /// <summary>Lists what can be read whose name holds the text typed (two characters at least); a later search replaces an earlier one.</summary>
    public async Task SearchAsync(CancellationToken cancellationToken = default)
    {
        int search = ++_search;
        string text = Source.Trim();
        if (_find is null || text.Length < 2)
        {
            Show([], string.Empty);
            return;
        }
        SearchNote = "Searching... (the first time, the engine starts and reads the metadata)";
        try
        {
            SourcesResponse found = await _find(new SourcesRequest { SourceType = Kind.SourceType, Text = text }, cancellationToken);
            if (search != _search) return;
            Show(found.Sources, found.Sources.Count == 0 ? $"Nothing found with \"{text}\"." : found.More ? $"The first {found.Sources.Count}: type more of the name." : string.Empty);
        }
        catch (Exception ex) when (ex is EngineException or OperationCanceledException)
        {
            if (search == _search) Show([], ex.Message);
        }
    }

    private void Show(IReadOnlyList<string> sources, string note)
    {
        // Only what changed: the box showing the list keeps what is typed in it.
        for (int i = Sources.Count - 1; i >= 0; i--) if (!sources.Contains(Sources[i])) Sources.RemoveAt(i);
        for (int i = 0; i < sources.Count; i++) if (i >= Sources.Count || Sources[i] != sources[i]) Sources.Insert(i, sources[i]);
        while (Sources.Count > sources.Count) Sources.RemoveAt(Sources.Count - 1);
        SearchNote = note;
    }

    partial void OnSourceChanged(string value)
    {
        if (Name.Trim() != _suggested) return;
        // The table of a data provider without its Tmp, as Visual Studio's reports name their datasets.
        string last = value.Trim().Split('.')[^1];
        if (Kind.SourceType == NewDataSet.DataProvider && !value.Contains('.')) last = string.Empty;
        if (last.EndsWith("Tmp", StringComparison.Ordinal) && last.Length > 3) last = last[..^3];
        Name = _suggested = NamePattern.IsMatch(last) ? last : string.Empty;
    }

    partial void OnKindChanged(DataSetKind value)
    {
        _search++;
        Show([], string.Empty);
        Source = string.Empty;
    }
}
