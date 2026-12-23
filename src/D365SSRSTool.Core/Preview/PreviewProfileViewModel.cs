using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using D365KnowledgeBase.Reports;
using D365SSRSTool.Contracts;

namespace D365SSRSTool.Core.Preview;

/// <summary>A data profile in the list; the first entry, without a profile, is plain random data.</summary>
public sealed record ProfileChoice(string Title, PreviewProfile? Profile);

/// <summary>
/// The data the preview renders with, for the report shown: random rows, parameter values set by hand, datasets given
/// row by row. It is a working copy of the profile chosen (or of plain random data): edits apply at the next render,
/// and <see cref="Save"/> writes them to the profile named in <see cref="Name"/>. Nothing is chosen for a report until
/// the user chooses: the preview renders nothing before (<see cref="HasChoice"/>).
/// </summary>
public sealed partial class PreviewProfileViewModel : ObservableObject
{
    public const string RandomTitle = "Random data";

    private static readonly IReadOnlyDictionary<string, IReadOnlySet<string>> NoneUsed = new Dictionary<string, IReadOnlySet<string>>();

    private readonly Dictionary<string, string> _pinned = new(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyDictionary<string, IReadOnlySet<string>> _used = NoneUsed;
    private AxReportFile? _file;
    private bool _loading;

    public PreviewProfileViewModel(PreviewProfileStore store)
    {
        Store = store;
        Choices.Add(new ProfileChoice(RandomTitle, null));
    }

    public PreviewProfileStore Store { get; }

    /// <summary>The report the data is for; null when none is shown.</summary>
    public string? Report { get; private set; }

    /// <summary><see cref="RandomTitle"/>, then the report's saved profiles.</summary>
    public ObservableCollection<ProfileChoice> Choices { get; } = [];

    /// <summary>Choosing one replaces the working copy with it; null until the user chooses, for each report.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasChoice))]
    public partial ProfileChoice? SelectedChoice { get; set; }

    /// <summary>Random data or a profile was chosen: the preview may render.</summary>
    public bool HasChoice => SelectedChoice is not null;

    /// <summary>The name <see cref="Save"/> writes to: the chosen profile's, or a new one typed in.</summary>
    [ObservableProperty]
    public partial string Name { get; set; } = string.Empty;

    /// <summary>Random rows per dataset not given row by row (0 to 1000).</summary>
    [ObservableProperty]
    public partial int Rows { get; set; } = 3;

    /// <summary>The rows of plain random data: what <see cref="Rows"/> returns to with <see cref="RandomTitle"/> (a setting).</summary>
    public int DefaultRows { get; set; } = 3;

    /// <summary>The working copy differs from what was chosen.</summary>
    [ObservableProperty]
    public partial bool IsModified { get; private set; }

    /// <summary>What the last action did or why it could not (import, save, a profile that does not fit the report).</summary>
    [ObservableProperty]
    public partial string? Message { get; private set; }

    /// <summary>The report's datasets, each random or given.</summary>
    public ObservableCollection<DataSetEditor> DataSets { get; } = [];

    [ObservableProperty]
    public partial DataSetEditor? SelectedDataSet { get; set; }

    public int GivenCount => DataSets.Count(d => d.IsGiven);

    /// <summary>Parameter values set by hand (by the profile or in the panel), sent with every render.</summary>
    public IReadOnlyDictionary<string, string> Pinned => _pinned;

    /// <summary>Every dataset's rows at the last render, for <see cref="KeepRenderedRows"/>.</summary>
    public IReadOnlyList<DataSetRows> LastRendered { get; set; } = [];

    /// <summary>A profile (or plain random data) was chosen, or the chosen profile deleted: the preview renders again.</summary>
    public event EventHandler? Applied;

    /// <summary>Shows the data of <paramref name="report"/>: its datasets and its profiles, none chosen.</summary>
    /// <param name="used">The fields the design shown reads, by dataset: the editors list them first.</param>
    public void Use(string? report, AxReportFile? file, IReadOnlyDictionary<string, IReadOnlySet<string>>? used = null)
    {
        used ??= NoneUsed;
        bool sameReport = report is not null && string.Equals(report, Report, StringComparison.OrdinalIgnoreCase);
        if (sameReport && ReferenceEquals(file, _file))
        {
            if (ReferenceEquals(used, _used)) return;
            _used = used;                                    // another design of the report: only the column order changes
            Quietly(() => Rebuild(KeptRows(), Unsent()));
            return;
        }
        if (report is null && Report is null) return;

        List<DataSetRows> kept = sameReport ? KeptRows() : [];
        HashSet<string> unsent = sameReport ? Unsent() : [];
        Report = report;
        _file = file;
        _used = used;
        LastRendered = [];
        Quietly(() =>
        {
            Rebuild(kept, unsent);
            if (sameReport) return;                          // the file was read again: the working copy stays

            Message = null;
            ListChoices(selected: null);
            SelectedChoice = null;
            Load(null);
        });
    }

    partial void OnSelectedChoiceChanged(ProfileChoice? value)
    {
        if (_loading || value is null) return;
        Quietly(() => Load(value.Profile));
        Applied?.Invoke(this, EventArgs.Empty);
    }

    partial void OnRowsChanged(int value)
    {
        if (value < 0) { Rows = 0; return; }
        if (value > 1000) { Rows = 1000; return; }
        if (_loading) return;
        if (SelectedChoice?.Profile is null) DefaultRows = value;
        else IsModified = true;
    }

    /// <summary>Sets a parameter's value for every render from now on.</summary>
    public void Pin(string name, string value)
    {
        if (_pinned.TryGetValue(name, out string? old) && old == value) return;
        _pinned[name] = value;
        if (!_loading) IsModified = true;
    }

    /// <summary>Lets the preview choose the parameter's value again.</summary>
    public void Unpin(string name)
    {
        if (_pinned.Remove(name) && !_loading) IsModified = true;
    }

    public bool IsPinned(string name) => _pinned.ContainsKey(name);

    /// <summary>The first value of a given dataset that is not of its field's type, as a message; null when all are.</summary>
    public string? Validate() => DataSets.Where(d => d.IsGiven).Select(d => d.Validate()).FirstOrDefault(m => m is not null);

    /// <summary>Puts the working copy into the request: random rows, set parameters, given datasets.</summary>
    public void Apply(PreviewRequest request)
    {
        request.Rows = Rows;
        request.Parameters.AddRange(_pinned.Select(p => new NameValue(p.Key, p.Value)));
        request.DataSets.AddRange(DataSets.Where(d => d.IsGiven).Select(d => d.ToRows()));
    }

    /// <summary>The working copy as a profile named <see cref="Name"/>.</summary>
    public PreviewProfile ToProfile() => new()
    {
        Report = Report ?? string.Empty,
        Name = Name.Trim(),
        Rows = Rows,
        Parameters = _pinned.Select(p => new NameValue(p.Key, p.Value)).ToList(),
        DataSets = DataSets.Where(d => d.IsGiven).Select(d => d.ToRows()).ToList(),
    };

    /// <summary>Saving would replace a profile other than the one chosen (the view asks first).</summary>
    public bool SaveReplacesAnother =>
        Report is not null && Name.Trim().Length > 0 && Store.Exists(Report, Name)
        && !string.Equals(SelectedChoice?.Profile?.Name, Name.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>Writes the working copy to the profile named <see cref="Name"/> and chooses it.</summary>
    /// <returns>False, with <see cref="Message"/> saying why, when there is no report or no name.</returns>
    /// <exception cref="IOException">The file cannot be written.</exception>
    public bool Save()
    {
        if (Report is null) { Message = "Open a report first."; return false; }
        if (Name.Trim().Length == 0) { Message = "Type a name for the profile, then Save."; return false; }

        PreviewProfile profile = ToProfile();
        Store.Save(profile);
        ListChoices(selected: profile.Name);
        IsModified = false;
        Message = $"Saved \"{profile.Name}\" in {Store.Root}.";
        return true;
    }

    /// <summary>Deletes the chosen profile; nothing is chosen then.</summary>
    public void Delete()
    {
        if (Report is null || SelectedChoice?.Profile is not { } profile) return;
        Store.Delete(Report, profile.Name);
        ListChoices(selected: null);
        Message = $"Deleted \"{profile.Name}\": choose the data again.";
        Quietly(() =>
        {
            SelectedChoice = null;
            Load(null);
        });
        Applied?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Adds the profile in <paramref name="path"/> to the store; chooses it when it is for this report. A capture of the
    /// X++ helper (<see cref="CapturedData"/>) becomes a profile of the report shown, chosen at once.
    /// </summary>
    /// <exception cref="InvalidDataException">Not a profile or capture, or one from a newer version.</exception>
    /// <exception cref="IOException">The file cannot be read or the profile cannot be saved.</exception>
    public void Import(string path)
    {
        if (CapturedData.TryRead(path) is { } capture)
        {
            ImportCapture(capture);
            return;
        }

        PreviewProfile profile = Store.Import(path);
        if (!string.Equals(profile.Report, Report, StringComparison.OrdinalIgnoreCase))
        {
            Message = $"Imported \"{profile.Name}\" for {profile.Report}: open that report to use it.";
            return;
        }

        ListChoices(selected: null);
        Message = $"Imported \"{profile.Name}\".";
        SelectedChoice = Choices.FirstOrDefault(c => c.Profile?.Name == profile.Name) ?? SelectedChoice;
    }

    private void ImportCapture(CapturedData capture)
    {
        if (Report is null || _file is null)
        {
            Message = $"A capture of {capture.DataProvider} becomes a profile of the report shown: open the report first.";
            return;
        }

        var notes = new List<string>();
        PreviewProfile profile = CaptureImport.ToProfile(capture, Report, _file, DefaultRows, notes);
        if (profile.DataSets.Count == 0)
        {
            Message = $"No dataset of {Report} reads {capture.DataProvider}: nothing imported.";
            return;
        }

        Store.SaveAsNew(profile);
        ListChoices(selected: null);
        Message = $"Imported the capture of {capture.DataProvider} as \"{profile.Name}\"."
                  + (notes.Count > 0 ? " " + string.Join(" ", notes) : string.Empty);
        SelectedChoice = Choices.FirstOrDefault(c => c.Profile?.Name == profile.Name) ?? SelectedChoice;
    }

    /// <summary>Writes the working copy to <paramref name="path"/>, as a file to send or import elsewhere.</summary>
    /// <exception cref="IOException">The file cannot be written.</exception>
    public void Export(string path)
    {
        PreviewProfile profile = ToProfile();
        if (profile.Name.Length == 0) profile.Name = SelectedChoice?.Profile?.Name ?? RandomTitle;
        PreviewProfileStore.WriteFile(profile, path);
        Message = $"Exported to {path}.";
    }

    /// <summary>Gives <paramref name="dataSet"/> the rows it had at the last render (random ones, to edit from).</summary>
    /// <returns>False when the last render did not have that dataset.</returns>
    public bool KeepRenderedRows(DataSetEditor dataSet)
    {
        DataSetRows? rows = LastRendered.FirstOrDefault(r => string.Equals(r.Name, dataSet.Name, StringComparison.OrdinalIgnoreCase));
        if (rows is null)
        {
            Message = $"The last render had no {dataSet.Name} (the design shown does not use it): refresh first.";
            return false;
        }
        dataSet.Fill(rows);
        dataSet.IsGiven = true;
        return true;
    }

    /// <summary>The working copy becomes <paramref name="profile"/>, or plain random data.</summary>
    private void Load(PreviewProfile? profile)
    {
        Name = profile?.Name ?? string.Empty;
        Rows = profile?.Rows ?? DefaultRows;
        _pinned.Clear();
        foreach (NameValue value in profile?.Parameters ?? [])
            if (!string.IsNullOrEmpty(value.Name) && value.Value is not null) _pinned[value.Name] = value.Value;

        List<string> unknown = Rebuild(profile?.DataSets ?? []);
        if (unknown.Count > 0) Message = $"\"{profile?.Name}\" has data this report does not have: {string.Join(", ", unknown)}.";
        IsModified = false;
    }

    /// <summary>
    /// One editor per dataset of the report, filled from <paramref name="given"/> (sent, except the datasets named in
    /// <paramref name="unsent"/>: rows kept with "Use these rows" off); returns what did not fit.
    /// </summary>
    private List<string> Rebuild(IReadOnlyList<DataSetRows> given, IReadOnlySet<string>? unsent = null)
    {
        string? selected = SelectedDataSet?.Name;
        foreach (DataSetEditor editor in DataSets) editor.Changed -= OnDataSetChanged;
        DataSets.Clear();

        var unknown = new List<string>();
        var rows = given.GroupBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Last(), StringComparer.OrdinalIgnoreCase);
        foreach (AxReportDataSetEntry dataSet in _file?.DataSets ?? [])
        {
            var editor = new DataSetEditor(dataSet, _used.GetValueOrDefault(dataSet.Name));
            if (rows.Remove(dataSet.Name, out DataSetRows? data))
            {
                unknown.AddRange(editor.Fill(data).Select(c => $"{dataSet.Name}.{c}"));
                editor.IsGiven = unsent?.Contains(dataSet.Name) != true;
            }
            editor.Changed += OnDataSetChanged;
            DataSets.Add(editor);
        }
        unknown.InsertRange(0, rows.Keys);

        SelectedDataSet = DataSets.FirstOrDefault(d => d.Name == selected) ?? DataSets.FirstOrDefault();
        OnPropertyChanged(nameof(GivenCount));
        return unknown;
    }

    /// <summary>The rows of every dataset that has some, sent or not (rebuilding the editors keeps them).</summary>
    private List<DataSetRows> KeptRows() => DataSets.Where(d => d.IsGiven || d.RowCount > 0).Select(d => d.ToRows()).ToList();

    private HashSet<string> Unsent() =>
        DataSets.Where(d => !d.IsGiven && d.RowCount > 0).Select(d => d.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

    private void ListChoices(string? selected) => Quietly(() =>
    {
        while (Choices.Count > 1) Choices.RemoveAt(1);
        if (Report is not null)
        {
            var problems = new List<string>();
            foreach (PreviewProfile profile in Store.List(Report, problems)) Choices.Add(new ProfileChoice(profile.Name, profile));
            if (problems.Count > 0) Message = "Profiles left out: " + string.Join(" ", problems);
        }
        if (selected is not null)
            SelectedChoice = Choices.FirstOrDefault(c => string.Equals(c.Profile?.Name, selected, StringComparison.OrdinalIgnoreCase)) ?? SelectedChoice;
    });

    /// <summary>Runs <paramref name="action"/> as loading: what it changes is not an edit, and choosing does not apply.</summary>
    private void Quietly(Action action)
    {
        bool was = _loading;
        _loading = true;
        try
        {
            action();
        }
        finally
        {
            _loading = was;
        }
    }

    private void OnDataSetChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(GivenCount));
        if (!_loading) IsModified = true;
    }
}
