using System.Globalization;
using System.Xml;
using D365KnowledgeBase.Reports;

namespace D365SSRSTool.Core.Design;

/// <summary>
/// Cells merged and split as Visual Studio's designer does it. In the body, cells of one row whose columns are in the
/// same column group; in the corner, any rectangle. A header cell spans what its group holds: it is neither merged nor
/// split. The merged cell keeps the first one's item; split, each cell it covered gets a textbox styled as that item.
/// </summary>
public sealed partial class TablixEditor
{
    /// <summary>
    /// Merges the cells these items fill into the first one. Refused for a single cell, cells with others between them, or
    /// when <paramref name="veto"/> says no about the items the other cells lose.
    /// </summary>
    /// <param name="removed">The items gone with the cells merged into the first one.</param>
    public IReadOnlyList<RdlChange> Merge(IReadOnlyCollection<XmlElement> items, Func<IReadOnlyList<XmlElement>, string?>? veto, out IReadOnlyList<XmlElement> removed)
    {
        (List<RdlTablixCell> cells, IReadOnlyList<IReadOnlyList<RdlTablixCell>> rows, bool corner) = CellsOf(items);
        if (cells.Count < 2) throw new TablixEditException("Select the cells to merge first: Shift+click the last one.");

        int top = cells.Min(c => c.Row), left = cells.Min(c => c.Column);
        int bottom = cells.Max(c => c.Row + c.RowSpan) - 1, right = cells.Max(c => c.Column + c.ColSpan) - 1;
        if (!corner && bottom > top) throw new TablixEditException("SSRS merges the cells of one row only: select cells side by side.");

        RdlTablixCell?[,] owners = Owners(rows, rows.Max(r => r.Count));
        for (int r = top; r <= bottom; r++)
            for (int c = left; c <= right; c++)
                if (owners[r, c] is not { } owner || !cells.Contains(owner))
                    throw new TablixEditException("There are other cells between those: select them too.");

        if (!corner)
        {
            IReadOnlyList<RdlTablixMember> leaves = Leaves(TablixAxis.Column);
            string? group = NearestGroup(leaves[left])?.GroupName;
            for (int c = left + 1; c <= right; c++)
                if (NearestGroup(leaves[c])?.GroupName is var other && other != group)
                    throw new TablixEditException($"Columns {left + 1} and {c + 1} are not in the same column group ({group ?? "none"}, {other ?? "none"}): SSRS cannot merge across them.");
        }

        RdlTablixCell kept = owners[top, left]!;
        List<RdlTablixCell> others = [.. cells.Where(c => c != kept)];
        removed = [.. others.SelectMany(c => ItemsUnder(c.CellContents))];
        if (veto?.Invoke(removed) is { } reason) throw new TablixEditException(reason);

        Begin();
        foreach (RdlTablixCell other in others)
        {
            _changes.Add(RdlChange.InsertElement(other.Element, E(other.Element.LocalName), after: true));
            _changes.Add(RdlChange.RemoveElement(other.Element));
        }
        SetSpan(kept, "ColSpan", right - left + 1);
        SetSpan(kept, "RowSpan", bottom - top + 1);
        return [.. _changes];
    }

    /// <summary>Splits the merged cells among those these items fill. Refused when none is merged.</summary>
    public IReadOnlyList<RdlChange> Split(IReadOnlyCollection<XmlElement> items)
    {
        (List<RdlTablixCell> cells, IReadOnlyList<IReadOnlyList<RdlTablixCell>> rows, _) = CellsOf(items);
        cells.RemoveAll(c => c.ColSpan == 1 && c.RowSpan == 1);
        if (cells.Count == 0) throw new TablixEditException("Select a merged cell first.");

        Begin();
        foreach (RdlTablixCell cell in cells)
        {
            (int bottom, int right) = (cell.Row + cell.RowSpan, cell.Column + cell.ColSpan);
            for (int r = cell.Row; r < Math.Min(bottom, rows.Count); r++)
                for (int c = cell.Column; c < Math.Min(right, rows[r].Count); c++)
                    if (rows[r][c].CellContents is null)
                        _changes.Add(RdlChange.AddElement(rows[r][c].Element, E("CellContents", NewTextbox(cell.Content))));
            SetSpan(cell, "ColSpan", 1);
            SetSpan(cell, "RowSpan", 1);
        }
        return [.. _changes];
    }

    /// <summary>The body or corner cells these items fill whole; null when one fills none (a header, an item inside a rectangle).</summary>
    public static IReadOnlyList<RdlTablixCell>? CellsFilled(RdlTablix tablix, IReadOnlyCollection<XmlElement> items)
    {
        List<RdlTablixCell> cells = [.. tablix.Rows.Concat(tablix.CornerRows).SelectMany(r => r).Where(c => c.Content is { } content && items.Contains(content.Element))];
        return cells.Count == items.Count ? cells : null;
    }

    private (List<RdlTablixCell> Cells, IReadOnlyList<IReadOnlyList<RdlTablixCell>> Rows, bool Corner) CellsOf(IReadOnlyCollection<XmlElement> items)
    {
        foreach (bool corner in new[] { false, true })
        {
            IReadOnlyList<IReadOnlyList<RdlTablixCell>> rows = corner ? _tablix.CornerRows : _tablix.Rows;
            List<RdlTablixCell> cells = [.. rows.SelectMany(r => r).Where(c => c.Content is { } content && items.Contains(content.Element))];
            if (cells.Count == items.Count && cells.Count > 0) return (cells, rows, corner);
        }
        throw new TablixEditException("Cells are merged and split inside the body of a tablix, or inside its corner: a header cell spans what its group holds.");
    }

    private void SetSpan(RdlTablixCell cell, string name, int span)
    {
        int before = name == "ColSpan" ? cell.ColSpan : cell.RowSpan;
        if (span != before) Add(RdlChange.SetProperty(cell.CellContents, name, span == 1 ? null : span.ToString(CultureInfo.InvariantCulture)));
    }
}
