using System.Xml;
using D365KnowledgeBase.Reports;
using D365SSRSTool.Core.Design;

namespace D365SSRSTool.Core.ViewModels;

/// <summary>
/// What the Add group dialog starts from for the selected cell: where the group goes (around or beside
/// <see cref="Around"/>, a group name or "row 3"), a free name, and the fields of the tablix's dataset to group by.
/// </summary>
public sealed record TablixGroupDraft(TablixAxis Axis, GroupPlacement Placement, string Tablix, string Around, string Name, IReadOnlyList<string> Expressions);

/// <summary>
/// Editing: groups of the tablix around the selected cell added (around its group, or beside it) and deleted (alone
/// or with their rows), each one undo step (<see cref="TablixEditor.AddGroup"/>, <see cref="TablixEditor.DeleteGroup"/>).
/// </summary>
public sealed partial class DesignViewModel
{
    /// <summary>The defaults of a new group at the selected cell; null when no tablix cell is selected or its tablix cannot be edited.</summary>
    public TablixGroupDraft? NewGroupDraft(TablixAxis axis, GroupPlacement placement)
    {
        if (Document is not { } document || SelectedCell is not { } cell) return null;
        try
        {
            var editor = new TablixEditor(document, cell.Tablix);
            int index = axis == TablixAxis.Row ? cell.Row : cell.Column;
            string around = (NamedGroup(axis) ?? editor.GroupOf(axis, index)) is { } group ? $"the group {group}" : $"{Line(axis)} {index + 1}";
            return new TablixGroupDraft(axis, placement, cell.Tablix.Name, around, editor.SuggestGroupName(), FieldExpressions(cell.Tablix));
        }
        catch (TablixEditException)
        {
            return null;
        }
    }

    /// <summary>Adds the group at the selected cell and selects the first cell of its header row (or of its rows). Returns why it was refused, or null.</summary>
    public string? AddTablixGroup(TablixGroupSpec spec)
    {
        if (Document is not { } document) return Refuse("Open a report first.");
        if (SelectedCell is not { } cell) return Refuse("Select a cell of a tablix first (a header or corner cell will not do).");

        var editor = new TablixEditor(document, cell.Tablix);
        int index = spec.Axis == TablixAxis.Row ? cell.Row : cell.Column;
        bool asLine = SelectedLines is not null;
        try
        {
            string around = (NamedGroup(spec.Axis) ?? editor.GroupOf(spec.Axis, index)) is { } group ? $"the group {group}" : $"{Line(spec.Axis)} {index + 1}";
            List<RdlChange> changes = [.. editor.AddGroup(spec, index, out int first, NamedGroup(spec.Axis))];
            string grown = Grow(changes, [cell.Tablix.Element]);
            string name = spec.Name.Trim();
            Do(new DesignEdit($"Group {name} added to {cell.Tablix.Name}", changes));
            SelectMade(cell, spec.Axis, first, asLine);
            string where = spec.Placement switch
            {
                GroupPlacement.Parent => $"around {around}",
                GroupPlacement.Before => $"before {around}",
                _ => $"after {around}",
            };
            string lines = editor.Created.Count == 0 ? string.Empty : $"; new textboxes {string.Join(", ", editor.Created)}";
            Status = $"Added the group {name} to {cell.Tablix.Name}, {where}, grouped by {spec.Expression.Trim()}{lines}.{grown}";
            return null;
        }
        catch (TablixEditException ex)
        {
            return Refuse(ex.Message);
        }
    }

    /// <summary>
    /// Deletes the group around the selected cell's row (column): alone, its rows kept; or with them. Refused while an
    /// expression uses it as a scope, or (with its rows) reads one of their items from elsewhere.
    /// </summary>
    public string? DeleteTablixGroup(TablixAxis axis, bool withRows)
    {
        if (Document is not { } document) return Refuse("Open a report first.");
        if (SelectedCell is not { } cell) return Refuse("Select a cell of a tablix first (a header or corner cell will not do).");

        int index = axis == TablixAxis.Row ? cell.Row : cell.Column;
        var editor = new TablixEditor(document, cell.Tablix);
        bool asLine = SelectedLines is not null;
        try
        {
            string? name = NamedGroup(axis) ?? editor.GroupOf(axis, index);
            IReadOnlyList<RdlChange> changes = editor.DeleteGroup(axis, index, withRows, (group, items) => GroupInUse(document, group, items), NamedGroup(axis));
            SelectedItem = document.FindItem(cell.Tablix.Name);                  // first: with its rows, the cell goes
            Do(new DesignEdit($"Group {name} of {cell.Tablix.Name} deleted", changes));
            if (!withRows) SelectMade(cell, axis, index, asLine);
            Status = $"Deleted the group {name} of {cell.Tablix.Name}" + (withRows ? $" with its {Line(axis)}s." : $"; its {Line(axis)}s are kept.");
            return null;
        }
        catch (TablixEditException ex)
        {
            return Refuse(ex.Message);
        }
    }

    // An expression naming the group as a scope (Sum(..., "Group"), RunningValue, InScope...) outside what goes with it;
    // then, with its rows, the items an expression elsewhere reads.
    private string? GroupInUse(RdlDocument document, string group, IReadOnlyList<XmlElement> items)
    {
        foreach (RdlExpressionUse use in ScopeUses(group))
        {
            if (items.Any(item => IsUnder(use.Element, item))) continue;
            return $"{use.Owner?.Name ?? "The report"} uses the group {group} as a scope ({use.Property.Split('/')[^1]}: {use.Text}): change that expression first.";
        }
        foreach (XmlElement reference in NameReferences(document, group))
        {
            if (items.Any(item => IsUnder(reference, item))) continue;
            string owner = reference.SelectSingleNode("ancestor::*[@Name][1]/@Name")?.Value ?? "The report";
            return $"{owner} sorts interactively within the group {group} ({reference.LocalName}): change its interactive sort first.";
        }
        return items.Count == 0 ? null : ReadElsewhere(document, items);
    }

    // The elements naming a group by its name, not in an expression: an interactive sort's scope and target.
    private static List<XmlElement> NameReferences(RdlDocument document, string group) =>
        document.Xml.SelectNodes("//*[local-name()='SortExpressionScope' or local-name()='SortTarget']")!.Cast<XmlElement>()
            .Where(e => e.InnerText.Trim().Equals(group, StringComparison.OrdinalIgnoreCase))
            .ToList();

    // The expressions naming a group as a scope: its name as a string literal.
    private IEnumerable<RdlExpressionUse> ScopeUses(string group) =>
        _uses.Where(u => u.Text.Contains("\"" + group + "\"", StringComparison.OrdinalIgnoreCase));

    // The fields of a data region's dataset, as expressions (=Fields!Name.Value).
    private List<string> FieldExpressions(RdlReportItem region)
    {
        string? dataSet = region.DataSetName ?? _onlyDataSet;
        return Data.SelectMany(n => n.Children)
            .Where(n => n.Kind == DataNodeKind.Field && string.Equals(n.DataSet, dataSet, StringComparison.OrdinalIgnoreCase))
            .Select(n => $"=Fields!{n.Name}.Value")
            .ToList();
    }

    private static string Line(TablixAxis axis) => axis == TablixAxis.Row ? "row" : "column";
}
