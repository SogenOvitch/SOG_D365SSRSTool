using System.Xml;
using D365KnowledgeBase.Reports;
using D365SSRSTool.Core.Design;

namespace D365SSRSTool.Core.ViewModels;

/// <summary>
/// Step B: a tablix selected as Visual Studio's designer does it. The tablix whose bars the design shows, its cells,
/// rows and columns selected (one, a range, added to the selection), a row's height or a column's width sized, and the
/// tablix itself sized from its handles (its last or first column and row take the change).
/// </summary>
public sealed partial class DesignViewModel
{
    /// <summary>The tablix whose row and column bars the design shows: the one selected, or the one of the item, group, rows or columns selected.</summary>
    public TablixLayout? ActiveTablix => SelectionItem is { } item ? Layout?.TablixAround(item) : null;

    /// <summary>
    /// Selects the items of body cells <paramref name="row0"/>..<paramref name="row1"/> by <paramref name="column0"/>..<paramref name="column1"/>
    /// (inclusive, either order) of a tablix; <paramref name="add"/>: they join the selection. Returns how many were selected.
    /// </summary>
    public int SelectCells(RdlReportItem tablix, int row0, int column0, int row1, int column1, bool add = false)
    {
        if (tablix.AsTablix() is not { } t) return 0;
        var items = new List<RdlReportItem>(add ? SelectedItems : []);
        for (int r = Math.Max(0, Math.Min(row0, row1)); r <= Math.Max(row0, row1) && r < t.Rows.Count; r++)
            for (int c = Math.Max(0, Math.Min(column0, column1)); c <= Math.Max(column0, column1) && c < t.Rows[r].Count; c++)
                if (t.Rows[r][c].Content is { } content && !items.Any(i => i.Element == content.Element))
                    items.Add(content);
        if (items.Count == 0) return 0;
        SetSelection(items);
        return items.Count;
    }

    /// <summary>
    /// Selects the items of every cell across body rows (or columns) <paramref name="from"/>..<paramref name="to"/> of a
    /// tablix (a double-click on a bar); the rows themselves: <see cref="SelectLines"/>.
    /// </summary>
    public int SelectTablixBands(RdlReportItem tablix, TablixAxis axis, int from, int to, bool add = false)
    {
        int cells = axis == TablixAxis.Row
            ? SelectCells(tablix, from, 0, to, int.MaxValue - 1, add)
            : SelectCells(tablix, 0, from, int.MaxValue - 1, to, add);
        if (cells > 0) Status = $"{cells} cell{(cells == 1 ? "" : "s")} of {tablix.Name} selected.";
        return cells;
    }

    /// <summary>Selects the cells between two items filling body cells, or corner cells, of the same tablix (Shift+click); false when they do not.</summary>
    public bool SelectCellRange(RdlReportItem anchor, RdlReportItem to)
    {
        if (SelectCornerRange(anchor, to)) return true;
        if (CellOf(anchor) is not { } a || CellOf(to) is not { } b || a.Tablix.Element != b.Tablix.Element) return false;
        SelectCells(a.Tablix, a.Row, a.Column, b.Row, b.Column);
        Status = $"{SelectedItems.Count} cells of {a.Tablix.Name} selected.";
        return true;
    }

    private bool SelectCornerRange(RdlReportItem anchor, RdlReportItem to)
    {
        if (anchor.Parent?.AsTablix() is not { CornerRows: { Count: > 0 } rows } || to.Parent?.Element != anchor.Parent.Element) return false;
        List<RdlTablixCell> cells = [.. rows.SelectMany(r => r).Where(c => c.Content is not null)];
        if (cells.FirstOrDefault(c => c.Content!.Element == anchor.Element) is not { } a || cells.FirstOrDefault(c => c.Content!.Element == to.Element) is not { } b) return false;
        SetSelection([.. cells.Where(c => c.Row >= Math.Min(a.Row, b.Row) && c.Row <= Math.Max(a.Row, b.Row)
                                          && c.Column >= Math.Min(a.Column, b.Column) && c.Column <= Math.Max(a.Column, b.Column)).Select(c => c.Content!)]);
        Status = $"{SelectedItems.Count} corner cells of {anchor.Parent.Name} selected.";
        return true;
    }

    /// <summary>
    /// Sizes body row (or column) <paramref name="index"/> of a tablix by <paramref name="delta"/> inches, the tablix's own
    /// Height (Width) following: snapped to <see cref="Snap"/> unless <paramref name="free"/>, never under
    /// <see cref="MinimumSize"/>; one undo step. Returns why it was refused, or null.
    /// </summary>
    public string? SizeTablixBand(RdlReportItem tablix, TablixAxis axis, int index, double delta, bool free = false)
    {
        if (Document is null) return Refuse("Open a report first.");
        List<RdlChange> changes = BandChanges(tablix, axis, index, delta, !free, out string? refusal);
        if (refusal is not null) return Refuse(refusal);
        string what = axis == TablixAxis.Row ? "Height of row" : "Width of column";
        if (changes.Count == 0)
        {
            Status = $"{what} {index + 1} of {tablix.Name}: nothing to change.";
            return null;
        }
        string grown = Grow(changes, [tablix.Element]);
        Do(new DesignEdit($"{what} {index + 1} of {tablix.Name}", changes));
        TablixSizes(tablix, axis, out IReadOnlyList<XmlElement> sizes);
        Status = $"{(axis == TablixAxis.Row ? "Row" : "Column")} {index + 1} of {tablix.Name} is now {sizes[index].InnerText.Trim()} {(axis == TablixAxis.Row ? "high" : "wide")}.{grown}";
        return null;
    }

    // The changes sizing a body row (column): its Height (Width) and the tablix's own, by as much as it really changed.
    private List<RdlChange> BandChanges(RdlReportItem tablix, TablixAxis axis, int index, double delta, bool snap, out string? refusal)
    {
        refusal = null;
        var changes = new List<RdlChange>();
        if (!TablixSizes(tablix, axis, out IReadOnlyList<XmlElement> sizes) || index < 0 || index >= sizes.Count)
        {
            refusal = $"{tablix.Name} has no body {(axis == TablixAxis.Row ? "row" : "column")} {index + 1}.";
            return changes;
        }
        XmlElement size = sizes[index];
        RdlSize.TryParse(size.InnerText.Trim(), out RdlSize current);
        double wanted = current.Inches + delta;
        double inches = Math.Max(MinimumSize, snap ? Math.Round(wanted / Snap) * Snap : wanted);
        if (Math.Abs(inches - current.Inches) < 1e-9) return changes;
        if (RdlChange.SetText(size, Format(inches, current.Unit)) is { } change) changes.Add(change);

        string total = axis == TablixAxis.Row ? "Height" : "Width";
        if (RdlItems.Child(tablix.Element, total) is { } own && RdlSize.TryParse(own.InnerText.Trim(), out RdlSize ownSize)
            && RdlChange.SetText(own, Format(Math.Max(0, ownSize.Inches + inches - current.Inches), ownSize.Unit)) is { } ownChange)
            changes.Add(ownChange);
        return changes;
    }

    // The Height elements of a tablix's body rows (Width elements of its columns), in order.
    private static bool TablixSizes(RdlReportItem tablix, TablixAxis axis, out IReadOnlyList<XmlElement> sizes)
    {
        string path = axis == TablixAxis.Row
            ? "*[local-name()='TablixBody']/*[local-name()='TablixRows']/*[local-name()='TablixRow']/*[local-name()='Height']"
            : "*[local-name()='TablixBody']/*[local-name()='TablixColumns']/*[local-name()='TablixColumn']/*[local-name()='Width']";
        sizes = tablix.Element.SelectNodes(path)!.Cast<XmlElement>().ToList();
        return sizes.Count > 0;
    }

    // A tablix sized from its handles: the column (row) at the edge dragged takes the change; its position moves as any item's.
    private IEnumerable<RdlChange> TablixPlaceChanges(LayoutBox box, double left, double top, double width, double height, bool snap)
    {
        foreach (RdlChange change in PlaceChanges(box, left, top, 0, 0, snap)) yield return change;
        if (width != 0 && TablixSizes(box.Item, TablixAxis.Column, out IReadOnlyList<XmlElement> columns))
            foreach (RdlChange change in BandChanges(box.Item, TablixAxis.Column, left != 0 ? 0 : columns.Count - 1, width, snap, out _))
                yield return change;
        if (height != 0 && TablixSizes(box.Item, TablixAxis.Row, out IReadOnlyList<XmlElement> rows))
            foreach (RdlChange change in BandChanges(box.Item, TablixAxis.Row, top != 0 ? 0 : rows.Count - 1, height, snap, out _))
                yield return change;
    }
}
