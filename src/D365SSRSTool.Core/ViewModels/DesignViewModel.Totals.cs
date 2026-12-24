using D365KnowledgeBase.Reports;
using D365SSRSTool.Core.Design;

namespace D365SSRSTool.Core.ViewModels;

/// <summary>Add total row or column: before or after the group selected, or the one around the selected cell, one undo step (<see cref="TablixEditor.AddTotal"/>).</summary>
public sealed partial class DesignViewModel
{
    // The types Visual Studio's designer sums (its Integer and Float), as the report data shows them.
    private static readonly HashSet<string> NumericTypes = new(StringComparer.OrdinalIgnoreCase)
        { "Byte", "SByte", "Int16", "Int32", "Int64", "UInt16", "UInt32", "UInt64", "Single", "Double", "Decimal" };

    /// <summary>
    /// Adds the total of a row group (a row) or a column group (a column), once the formats of the dataset's number fields
    /// are read from their tables, and selects its first total. Returns why it was refused, or null.
    /// </summary>
    public async Task<string?> AddTablixTotalAsync(TablixAxis axis, bool before)
    {
        if (Document is not { } document) return Refuse("Open a report first.");
        if (SelectedCell is not { } cell || (SelectedGroup?.Axis ?? SelectedLines?.Axis ?? axis) != axis)
            return Refuse($"Select a {Line(axis)} group, or a cell in one, first.");
        (string? named, int edits) = (NamedGroup(axis), EditVersion);
        int index = axis == TablixAxis.Row ? cell.Row : cell.Column;

        IReadOnlyDictionary<string, string> formats;
        using (Activities.Begin("Reading the tables of the report's fields..."))
            formats = await FieldFormatsAsync(cell.Tablix);
        if (Document != document || EditVersion != edits || SelectedCell is not { } now || now.Tablix.Element != cell.Tablix.Element
            || (axis == TablixAxis.Row ? now.Row : now.Column, NamedGroup(axis)) != (index, named))
            return Refuse("The report or the selection changed while its tables were read: no total added.");

        var editor = new TablixEditor(document, cell.Tablix);
        try
        {
            string? group = named ?? editor.GroupOf(axis, index);
            List<RdlChange> changes = [.. editor.AddTotal(axis, index, before, field => IsNumeric(cell.Tablix, field), formats.GetValueOrDefault, out int at, out var totals, named)];
            string grown = Grow(changes, [cell.Tablix.Element]);
            Do(new DesignEdit($"Total of the group {group} added to {cell.Tablix.Name}", changes));
            SelectedItem = axis == TablixAxis.Row ? CellItem(cell.Tablix.Name, at, totals[0].Across) : CellItem(cell.Tablix.Name, totals[0].Across, at);
            Status = $"Added a total {(before ? "before" : "after")} the group {group} of {cell.Tablix.Name}: {string.Join(", ", totals.Select(t => t.Expression))}.{grown}";
            return null;
        }
        catch (TablixEditException ex)
        {
            return Refuse(ex.Message);
        }
    }

    // The formats of the region's fields by their extended data types, by field name: none for a report without the
    // parameter they read, or when the tables cannot be read (a total is still a total without its format).
    private async Task<IReadOnlyDictionary<string, string>> FieldFormatsAsync(RdlReportItem region)
    {
        var byName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string? dataSet = ScopeDataSet(region) ?? _onlyDataSet;
        if (!_parameterNodes.ContainsKey(NumberFormats.CultureParameter)
            || _file?.DataSets.FirstOrDefault(d => string.Equals(d.Name, dataSet, StringComparison.OrdinalIgnoreCase)) is not { } entry) return byName;

        List<AxReportFieldEntry> fields = [.. entry.Fields.Where(f => !string.IsNullOrEmpty(f.Alias) && IsNumeric(region, f.Name))];
        IReadOnlyDictionary<string, string> formats;
        try
        {
            formats = await NumberFormats.ReadAsync(PackagesFolder, [.. fields.Select(f => f.Alias)]);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return byName;
        }
        foreach (AxReportFieldEntry field in fields)
            if (formats.TryGetValue(field.Alias, out string? format)) byName[field.Name] = format;
        return byName;
    }

    // A field the report data does not know may be a number, as in Visual Studio.
    private bool IsNumeric(RdlReportItem region, string field)
    {
        string? dataSet = ScopeDataSet(region) ?? _onlyDataSet;
        DataNode? node = Data.SelectMany(n => n.Children)
            .FirstOrDefault(n => n.Kind == DataNodeKind.Field && string.Equals(n.DataSet, dataSet, StringComparison.OrdinalIgnoreCase)
                                 && string.Equals(n.Name, field, StringComparison.OrdinalIgnoreCase));
        return node is null || node.Detail is { } type && NumericTypes.Contains(type);
    }
}
