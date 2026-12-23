using System.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using D365KnowledgeBase.Reports;
using D365SSRSTool.Contracts;

namespace D365SSRSTool.Core.Preview;

/// <summary>
/// One dataset of the report in the data editor: random rows, or the rows typed here (or kept from a render). The
/// table has one text column per field that reads data (calculated fields are computed by the report); values are
/// checked against the field types before a render.
/// </summary>
public sealed partial class DataSetEditor : ObservableObject
{
    private readonly IReadOnlySet<string> _used;
    private bool _filling;

    /// <param name="used">The fields the design shown reads (by name, any case): they come first, then the others, each
    /// group in the report's order.</param>
    public DataSetEditor(AxReportDataSetEntry dataSet, IReadOnlySet<string>? used = null)
    {
        Name = dataSet.Name;
        IsEnumDataSet = dataSet.DataSourceType == AxReportDataSetEntry.EnumProvider;
        _used = used ?? new HashSet<string>();
        Fields = dataSet.Fields.Where(f => !f.IsCalculated).GroupBy(f => f.Name, StringComparer.OrdinalIgnoreCase).Select(g => g.First())
                               .OrderBy(f => IsUsed(f.Name) ? 0 : 1)       // a stable sort: the report's order within each group
                               .ToList();
        Table = new DataTable(Name);
        foreach (AxReportFieldEntry field in Fields) Table.Columns.Add(field.Name, typeof(string));

        Table.RowChanged += (_, _) => OnRowsEdited();
        Table.RowDeleted += (_, _) => OnRowsEdited();
        Table.TableCleared += (_, _) => OnRowsEdited();
    }

    public string Name { get; }

    /// <summary>An enum provider's dataset (the values of an enum, filled by D365 itself).</summary>
    public bool IsEnumDataSet { get; }

    public IReadOnlyList<AxReportFieldEntry> Fields { get; }

    /// <summary>The rows, one text column per field (named as the field).</summary>
    public DataTable Table { get; }

    /// <summary>
    /// Rows typed here, not random ones: sent with the request even when there are none (an empty dataset). Editing the
    /// rows turns it on; turning it off keeps them, unsent.
    /// </summary>
    [ObservableProperty]
    public partial bool IsGiven { get; set; }

    public int RowCount => Table.Rows.Cast<DataRow>().Count(r => r.RowState != DataRowState.Deleted);

    /// <summary>As the dataset list shows it: "Lines (random)", "Lines (2 rows)".</summary>
    public string Title => IsGiven ? $"{Name} ({RowCount} row{(RowCount == 1 ? "" : "s")})" : $"{Name} (random)";

    /// <summary>The rows or the mode changed (not while <see cref="Fill"/> runs).</summary>
    public event EventHandler? Changed;

    partial void OnIsGivenChanged(bool value) => RaiseChanged();

    /// <summary>The design shown reads the field: an expression of it names the field.</summary>
    public bool IsUsed(string field) => _used.Contains(field);

    /// <summary>The field's type as the report element gives it (<c>System.Double</c>), for a column header.</summary>
    public string? TypeOf(string field) =>
        Fields.FirstOrDefault(f => string.Equals(f.Name, field, StringComparison.OrdinalIgnoreCase))?.TypeName;

    /// <summary>Replaces the rows with <paramref name="rows"/> (columns by field name); returns the columns this dataset has no field for.</summary>
    public IReadOnlyList<string> Fill(DataSetRows rows)
    {
        List<string> columns = rows.Columns ?? [];
        int[] targets = columns.Select(c => Table.Columns.IndexOf(c)).ToArray();
        _filling = true;
        try
        {
            Table.BeginLoadData();
            Table.Clear();
            foreach (List<string> values in rows.Rows ?? [])
            {
                DataRow row = Table.NewRow();
                for (int c = 0; c < targets.Length && c < (values?.Count ?? 0); c++)
                    if (targets[c] >= 0) row[targets[c]] = (object?)values![c] ?? DBNull.Value;
                Table.Rows.Add(row);
            }
            Table.EndLoadData();
            Table.AcceptChanges();
        }
        finally
        {
            _filling = false;
        }
        RaiseChanged();
        return columns.Where((_, c) => targets[c] < 0).ToList();
    }

    /// <summary>The rows as text, every field a column; an empty cell is no value.</summary>
    public DataSetRows ToRows()
    {
        var rows = new DataSetRows(Name) { Columns = Fields.Select(f => f.Name).ToList() };
        foreach (DataRow row in Table.Rows)
        {
            if (row.RowState == DataRowState.Deleted) continue;
            rows.Rows.Add(Fields.Select((_, c) => row[c] is string s && s.Length > 0 ? s : null).ToList()!);
        }
        return rows;
    }

    /// <summary>The first value that is not of its field's type, as a message; null when all are.</summary>
    public string? Validate()
    {
        int number = 0;
        foreach (DataRow row in Table.Rows)
        {
            if (row.RowState == DataRowState.Deleted) continue;
            number++;
            for (int c = 0; c < Fields.Count; c++)
            {
                if (row[c] is not string text || text.Length == 0) continue;
                Type type = PreviewValues.ClrType(Fields[c].TypeName);
                if (!PreviewValues.TryParse(text, type, out _))
                    return $"Data for {Name}, row {number}, {Fields[c].Name}: \"{text}\" is not {PreviewValues.Expected(type)}.";
            }
        }
        return null;
    }

    private void OnRowsEdited()
    {
        if (_filling) return;
        if (!IsGiven) IsGiven = true;                        // raises Changed
        else RaiseChanged();
    }

    private void RaiseChanged()
    {
        if (_filling) return;
        OnPropertyChanged(nameof(RowCount));
        OnPropertyChanged(nameof(Title));
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
