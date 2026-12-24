using System.Xml;
using D365KnowledgeBase.Reports;
using D365SSRSTool.Core.Design;

namespace D365SSRSTool.Core.ViewModels;

/// <summary>A body cell of a tablix: the tablix, and the cell's row and column in its body.</summary>
public sealed record TablixCellRef(RdlReportItem Tablix, int Row, int Column);

/// <summary>
/// Editing: body rows and columns of the tablix around the selected cell inserted (inside or outside its group)
/// and deleted, each one undo step (<see cref="TablixEditor"/>).
/// </summary>
public sealed partial class DesignViewModel
{
    /// <summary>
    /// The body cell the selected item fills or sits in (the innermost tablix's), the first one of the selected group, or
    /// one of the last row or column selected; null when there is none.
    /// </summary>
    public TablixCellRef? SelectedCell => SelectedGroup is { } group ? CellOf(group) : SelectedLines is { } lines ? CellOf(lines) : CellOf(SelectedItem);

    /// <summary>The group selected, or the one around the selected cell's row or column (the menu then offers inside or outside it); null when none.</summary>
    public string? SelectedCellGroup(TablixAxis axis)
    {
        if (SelectedGroup is not null) return NamedGroup(axis);
        if (SelectedLines is { } lines && lines.Axis != axis) return null;
        if (Document is not { } document || SelectedCell is not { } cell) return null;
        try
        {
            return new TablixEditor(document, cell.Tablix).GroupOf(axis, axis == TablixAxis.Row ? cell.Row : cell.Column);
        }
        catch (TablixEditException)
        {
            return null;
        }
    }

    /// <summary>
    /// Inserts a body row above or below the selected cell's (inside its group, or outside the group around it) and
    /// selects the new cell under the selected one. Returns why it was refused, or null.
    /// </summary>
    public string? InsertTablixRow(bool below, bool outsideGroup = false) => InsertInTablix(TablixAxis.Row, below, outsideGroup);

    /// <summary>As <see cref="InsertTablixRow"/>, a body column left or right of the selected cell's.</summary>
    public string? InsertTablixColumn(bool right, bool outsideGroup = false) => InsertInTablix(TablixAxis.Column, right, outsideGroup);

    /// <summary>Deletes the selected cell's body row (every row selected), refused while an expression elsewhere reads one of its items.</summary>
    public string? DeleteTablixRow() => DeleteInTablix(TablixAxis.Row);

    /// <summary>As <see cref="DeleteTablixRow"/>, the selected cell's body column, or the columns selected.</summary>
    public string? DeleteTablixColumn() => DeleteInTablix(TablixAxis.Column);

    private string? InsertInTablix(TablixAxis axis, bool after, bool outsideGroup)
    {
        if (Document is not { } document) return Refuse("Open a report first.");
        TablixLines? lines = SelectedLines;
        if ((lines is not null && !after ? CellOf(lines, first: true) : SelectedCell) is not { } cell)
            return Refuse("Select a cell of a tablix first (a header or corner cell will not do).");

        var editor = new TablixEditor(document, cell.Tablix);
        int index = axis == TablixAxis.Row ? cell.Row : cell.Column;
        string what = axis == TablixAxis.Row ? "Row" : "Column";
        try
        {
            string? group = outsideGroup ? NamedGroup(axis) ?? editor.GroupOf(axis, index) : null;
            List<RdlChange> changes = [.. editor.Insert(axis, index, after, outsideGroup, out int at, NamedGroup(axis))];
            string grown = Grow(changes, [cell.Tablix.Element]);
            Do(new DesignEdit($"{what} {at + 1} inserted in {cell.Tablix.Name}", changes));
            SelectMade(cell, axis, at, asLine: lines is not null);
            Status = $"Inserted {what.ToLowerInvariant()} {at + 1} in {cell.Tablix.Name}" +
                     (group is null ? string.Empty : $", outside the group {group}") +
                     $": {editor.Created.Count} new textbox{(editor.Created.Count == 1 ? "" : "es")} ({string.Join(", ", editor.Created)}).{grown}";
            return null;
        }
        catch (TablixEditException ex)
        {
            return Refuse(ex.Message);
        }
    }

    private string? DeleteInTablix(TablixAxis axis)
    {
        if (Document is not { } document) return Refuse("Open a report first.");
        if (SelectedCell is not { } cell) return Refuse("Select a cell of a tablix first (a header or corner cell will not do).");

        IReadOnlyList<int> indexes = SelectedLines is { } lines && lines.Axis == axis ? lines.Indexes : [axis == TablixAxis.Row ? cell.Row : cell.Column];
        string what = $"{Line(axis)}{(indexes.Count == 1 ? "" : "s")} {string.Join(", ", indexes.Select(i => i + 1))}";
        try
        {
            IReadOnlyList<RdlChange> changes = new TablixEditor(document, cell.Tablix).Delete(axis, indexes, items => ReadElsewhere(document, items));
            SelectedItem = document.FindItem(cell.Tablix.Name);
            Do(new DesignEdit($"{char.ToUpperInvariant(what[0])}{what[1..]} of {cell.Tablix.Name} deleted", changes));
            Status = $"Deleted {what} of {cell.Tablix.Name}.";
            return null;
        }
        catch (TablixEditException ex)
        {
            return Refuse(ex.Message);
        }
    }

    /// <summary>The item filling body cell (<paramref name="row"/>, <paramref name="column"/>) of a tablix; null for a covered cell.</summary>
    private RdlReportItem? CellItem(string tablix, int row, int column) =>
        Document?.FindItem(tablix)?.AsTablix() is { } t && row < t.Rows.Count && column < t.Rows[row].Count ? t.Rows[row][column].Content : null;

    // The innermost tablix body cell holding the item: the item is its content, or inside it (a rectangle's item).
    private static TablixCellRef? CellOf(RdlReportItem? item)
    {
        for (RdlReportItem? x = item; x?.Parent is { } parent; x = parent)
        {
            if (parent.Kind != "Tablix" || x.Element.ParentNode is not XmlElement { LocalName: "CellContents" } contents
                || contents.ParentNode is not XmlElement { LocalName: "TablixCell" } cellElement)
                continue;
            if (parent.AsTablix() is not { } tablix) return null;
            foreach (IReadOnlyList<RdlTablixCell> row in tablix.Rows)
                foreach (RdlTablixCell cell in row)
                    if (cell.Element == cellElement) return new TablixCellRef(parent, cell.Row, cell.Column);
            return null;    // a header or corner cell
        }
        return null;
    }
}
