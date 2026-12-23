using System.Xml;
using D365KnowledgeBase.Reports;

namespace D365SSRSTool.Core.Design;

/// <summary>
/// Body rows (or columns) of a tablix selected as themselves, not the items filling their cells: a row has its own
/// height and visibility. Each is identified by its leaf member's element, so it stays the same row while others are
/// inserted or deleted above it; in the tablix's order.
/// </summary>
public sealed record TablixLines(RdlReportItem Tablix, TablixAxis Axis, IReadOnlyList<RdlTablixMember> Members)
{
    /// <summary>The leaf members of a tablix's body rows (columns), in order; none for another item.</summary>
    public static IReadOnlyList<RdlTablixMember> Leaves(RdlReportItem tablix, TablixAxis axis) =>
        tablix.AsTablix() is not { } t ? [] : axis == TablixAxis.Row ? t.RowLeaves : t.ColumnLeaves;

    /// <summary>Where the rows (columns) are in the body now, from 0.</summary>
    public IReadOnlyList<int> Indexes
    {
        get
        {
            HashSet<XmlElement> selected = [.. Members.Select(m => m.Element)];
            return [.. Leaves(Tablix, Axis).Select((leaf, i) => selected.Contains(leaf.Element) ? i : -1).Where(i => i >= 0)];
        }
    }

    /// <summary><c>row 3 of Lines</c>, <c>columns 1, 2 of Lines</c>.</summary>
    public string Title
    {
        get
        {
            IReadOnlyList<int> at = Indexes;
            string what = Axis == TablixAxis.Row ? "row" : "column";
            return $"{what}{(at.Count == 1 ? "" : "s")} {string.Join(", ", at.Select(i => i + 1))} of {Tablix.Name}";
        }
    }

    public bool Holds(RdlReportItem tablix, TablixAxis axis, int index) =>
        axis == Axis && tablix.Element == Tablix.Element && Indexes.Contains(index);
}
