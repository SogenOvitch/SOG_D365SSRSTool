using CommunityToolkit.Mvvm.ComponentModel;
using D365KnowledgeBase.Reports;
using D365SSRSTool.Contracts;

namespace D365SSRSTool.Core.ViewModels;

/// <summary>Where a report parameter's default comes from.</summary>
public enum ParameterDefaultKind
{
    None,
    /// <summary>A value, or an expression starting with <c>=</c>.</summary>
    Value,
    /// <summary>A field of a dataset, as read: kept, not edited here.</summary>
    DataSet,
}

/// <summary>
/// The properties of one report parameter, as Visual Studio's Properties window shows them, for the parameter dialog:
/// read from the AxReport file, changed here, and turned into a request holding only what changed
/// (<see cref="ToRequest"/>), which <see cref="DesignViewModel.SaveParameterAsync"/> writes.
/// </summary>
public sealed partial class ReportParameterViewModel : ObservableObject
{
    private readonly AxReportParameterEntry _read;

    public ReportParameterViewModel(AxReportParameterEntry read, string? saveBlocker)
    {
        _read = read;
        SaveBlocker = saveBlocker;
        Name = read.Name;
        DataType = read.TypeName;
        PromptString = read.PromptString ?? string.Empty;
        UserVisibility = read.UserVisibility;
        AllowBlank = read.AllowBlank;
        Nullable = read.Nullable;
        MultiValue = read.MultiValue;
        DefaultKind = read.DefaultDataSet is not null ? ParameterDefaultKind.DataSet
                    : read.DefaultValue is not null ? ParameterDefaultKind.Value
                    : ParameterDefaultKind.None;
        DefaultValue = read.DefaultValue ?? string.Empty;
    }

    /// <summary>A parameter to add: its name and type are asked too.</summary>
    public static ReportParameterViewModel New(string? saveBlocker) =>
        new(new AxReportParameterEntry(string.Empty, null, null, null, AxReportParameterEntry.VisibleValue, false, false, false, null, null, null), saveBlocker) { IsNew = true };

    /// <summary>It is being added: its <see cref="Name"/> and <see cref="DataType"/> can be set.</summary>
    public bool IsNew { get; private init; }

    /// <summary>The types Visual Studio offers for a report parameter.</summary>
    public static IReadOnlyList<string> DataTypes { get; } = ["System.String", "System.Boolean", "System.DateTime", "System.Int32", "System.Single"];

    /// <summary>Visible, Hidden and Internal: the values of <c>UserVisibility</c>.</summary>
    public static IReadOnlyList<string> Visibilities { get; } = [AxReportParameterEntry.VisibleValue, "Hidden", "Internal"];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasChanges), nameof(CanWrite))]
    public partial string Name { get; set; }

    [ObservableProperty]
    public partial string DataType { get; set; }

    /// <summary>The parameter group it sits in, null when directly in the report's parameters.</summary>
    public string? Group => _read.Group;

    /// <summary>Why the report cannot be written where it is; null when it can.</summary>
    public string? SaveBlocker { get; }

    /// <summary>The dataset default as read ("Dataset!Field"), null when there is none.</summary>
    public string? DataSetDefault => _read.DefaultDataSet is null ? null : $"{_read.DefaultDataSet}!{_read.DefaultField}";

    /// <summary>The default can stay read from its dataset: offered only when it is.</summary>
    public bool HasDataSetDefault => _read.DefaultDataSet is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasChanges), nameof(CanWrite))]
    public partial string PromptString { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasChanges), nameof(CanWrite))]
    public partial string UserVisibility { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasChanges), nameof(CanWrite))]
    public partial bool AllowBlank { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasChanges), nameof(CanWrite))]
    public partial bool Nullable { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasChanges), nameof(CanWrite))]
    public partial bool MultiValue { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasChanges), nameof(CanWrite), nameof(IsNoDefault), nameof(IsValueDefault), nameof(IsDataSetDefault))]
    public partial ParameterDefaultKind DefaultKind { get; set; }

    /// <summary>The default value or expression; used when <see cref="DefaultKind"/> is <see cref="ParameterDefaultKind.Value"/>.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasChanges), nameof(CanWrite))]
    public partial string DefaultValue { get; set; }

    /// <summary>No default (the radio buttons of the dialog: each sets <see cref="DefaultKind"/>).</summary>
    public bool IsNoDefault
    {
        get => DefaultKind == ParameterDefaultKind.None;
        set { if (value) DefaultKind = ParameterDefaultKind.None; }
    }

    /// <summary>The default is a value or expression (its box is enabled).</summary>
    public bool IsValueDefault
    {
        get => DefaultKind == ParameterDefaultKind.Value;
        set { if (value) DefaultKind = ParameterDefaultKind.Value; }
    }

    /// <summary>The default stays read from its dataset.</summary>
    public bool IsDataSetDefault
    {
        get => DefaultKind == ParameterDefaultKind.DataSet;
        set { if (value && HasDataSetDefault) DefaultKind = ParameterDefaultKind.DataSet; }
    }

    /// <summary>Something differs from the file.</summary>
    public bool HasChanges => IsNew ? Name.Trim().Length > 0 : Differs(ToRequest());

    /// <summary>Something to write, and the report can be written.</summary>
    public bool CanWrite => HasChanges && SaveBlocker is null;

    /// <summary>
    /// The properties that differ from the file, the others null (kept). A value default left empty is no default; the
    /// dataset default is only ever kept or replaced.
    /// </summary>
    public ParameterRequest ToRequest()
    {
        var request = new ParameterRequest { Parameter = Name.Trim() };
        if (IsNew)
        {
            request.Action = ParameterRequest.Add;
            request.DataType = DataType == AxReportFieldEntry.DefaultTypeName ? null : DataType;
        }
        if (!string.Equals(PromptString.Trim(), _read.PromptString ?? string.Empty, StringComparison.Ordinal)) request.PromptString = PromptString.Trim();
        if (!string.Equals(UserVisibility, _read.UserVisibility, StringComparison.OrdinalIgnoreCase)) request.UserVisibility = UserVisibility;
        if (AllowBlank != _read.AllowBlank) request.AllowBlank = AllowBlank;
        if (Nullable != _read.Nullable) request.Nullable = Nullable;
        if (MultiValue != _read.MultiValue) request.MultiValue = MultiValue;

        string wanted = DefaultKind switch
        {
            ParameterDefaultKind.Value => DefaultValue,
            ParameterDefaultKind.None => string.Empty,
            _ => null!,
        };
        bool readValue = _read.DefaultValue is not null, readDataSet = _read.DefaultDataSet is not null;
        if (DefaultKind == ParameterDefaultKind.DataSet)
        {
            // kept as read
        }
        else if (wanted.Length == 0 ? readValue || readDataSet : readDataSet || !string.Equals(wanted, _read.DefaultValue, StringComparison.Ordinal))
        {
            request.DefaultValue = wanted;
        }
        return request;
    }

    private static bool Differs(ParameterRequest request) =>
        request.PromptString is not null || request.UserVisibility is not null || request.AllowBlank is not null ||
        request.Nullable is not null || request.MultiValue is not null || request.DefaultValue is not null;
}
