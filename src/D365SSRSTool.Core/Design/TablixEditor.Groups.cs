using System.Text.RegularExpressions;
using System.Xml;
using D365KnowledgeBase.Reports;

namespace D365SSRSTool.Core.Design;

/// <summary>Where a new group goes: around the group of the cell's row (column), or beside it.</summary>
public enum GroupPlacement
{
    Parent,
    Before,
    After,
}

/// <summary>
/// A group to add on an axis: its name and the expression it groups by; around the group of the cell
/// (<see cref="GroupPlacement.Parent"/>, with a header and a footer row or column inside it when asked) or beside it.
/// </summary>
public sealed record TablixGroupSpec(TablixAxis Axis, GroupPlacement Placement, string Name, string Expression, bool Header = false, bool Footer = false);

/// <summary>
/// Groups added and deleted, in the shape D365's designs hold them: a group member with no header cell of its own,
/// its header and footer rows static members inside it, kept with the group (<c>KeepWithGroup</c> After, Before). The
/// group acts on the member around a body row (column): its nearest group, else the row's own static member. Every
/// leaf keeps as many headers as before, so the hierarchy stays balanced and the corner as it is.
/// </summary>
public sealed partial class TablixEditor
{
    private static readonly Regex NamePattern = new("^[A-Za-z][A-Za-z0-9_]*$", RegexOptions.CultureInvariant);

    /// <summary>A free group name, <c>Tablix_Group1</c>, <c>Tablix_Group2</c>... as the designer named the groups of D365's reports.</summary>
    public string SuggestGroupName()
    {
        string prefix = _item.Name + "_Group";
        int n = 1;
        while (_names.Contains(prefix + n)) n++;
        return prefix + n;
    }

    /// <summary>
    /// Adds the group <paramref name="spec"/> at body row (column) <paramref name="index"/>: around its group (or its
    /// static member), with a new header row first and a footer row last inside it when asked (the header's first cell
    /// shows the group's value); or beside it, a grouped member with one new row (column). New rows are styled as the
    /// row they stand next to, and the tablix grows by them.
    /// </summary>
    /// <param name="firstIndex">The body row (column) to select afterwards: the header row, the group's first row, or the new row.</param>
    /// <param name="named">A group of the axis to act on instead of the nearest one at <paramref name="index"/>.</param>
    public IReadOnlyList<RdlChange> AddGroup(TablixGroupSpec spec, int index, out int firstIndex, string? named = null)
    {
        TablixAxis axis = spec.Axis;
        IReadOnlyList<RdlTablixMember> leaves = Leaves(axis);
        CheckIndex(axis, index, leaves.Count);
        string name = spec.Name.Trim(), expression = spec.Expression.Trim();
        if (!NamePattern.IsMatch(name)) throw new TablixEditException($"\"{name}\" is not a group name: a letter first, then letters, digits or _.");
        if (_names.Contains(name)) throw new TablixEditException($"The name {name} is already used in this report.");
        if (expression.Length == 0) throw new TablixEditException("Give the expression the group groups by.");

        RdlTablixMember target = named is not null ? FindGroup(named, out _) : NearestGroup(leaves[index]) ?? leaves[index];
        int first = IndexOf(leaves, FirstLeaf(target)), last = IndexOf(leaves, LastLeaf(target));
        bool parent = spec.Placement == GroupPlacement.Parent, after = spec.Placement == GroupPlacement.After;
        bool header = parent && spec.Header, footer = parent && spec.Footer;
        int at = after ? last + 1 : first;
        IReadOnlyList<IReadOnlyList<RdlTablixCell>> rows = _tablix.Rows;
        RdlTablixCell?[,] owners = Owners(rows, Count(TablixAxis.Column));
        if (axis == TablixAxis.Row)
        {
            if (!parent || header) CheckNoRowSpanAcross(rows, at);
            if (footer) CheckNoRowSpanAcross(rows, last + 1);
        }

        Begin();
        try
        {
            double grown = 0;
            XmlElement group = E("Group", E("GroupExpressions", E("GroupExpression", expression)));
            group.SetAttribute("Name", name);
            if (parent)
            {
                // The header row goes in first (the target's rows move down one), then the footer after them; the
                // target's member is copied into the new group and the original taken away (Undo puts it back).
                var children = new List<XmlElement>();
                if (header)
                {
                    grown += Inches(InsertLine(axis, rows, owners, first, first, expression));
                    children.Add(NewMember(PathFrom(target, FirstLeaf(target)), axis == TablixAxis.Row ? "After" : null, null));
                }
                children.Add(RdlItems.Unindented(target.Element));
                if (footer)
                {
                    // Read again after the header: the target's rows (columns) are one further on.
                    int shift = header ? 1 : 0;
                    if (header) (rows, owners) = (_tablix.Rows, Owners(_tablix.Rows, Count(TablixAxis.Column)));
                    grown += Inches(InsertLine(axis, rows, owners, last + shift, last + 1 + shift, null));
                    children.Add(NewMember(PathFrom(target, LastLeaf(target)), axis == TablixAxis.Row ? "Before" : null, null));
                }
                _changes.Add(RdlChange.InsertElement(target.Element, E("TablixMember", group, E("TablixMembers", [.. children])), after: false));
                _changes.Add(RdlChange.RemoveElement(target.Element));
                firstIndex = first;
            }
            else
            {
                RdlTablixMember boundary = after ? LastLeaf(target) : FirstLeaf(target);
                grown += Inches(InsertLine(axis, rows, owners, IndexOf(leaves, boundary), at, null));
                XmlElement member = NewMember(PathFrom(target, boundary), null, null, outerHeaderValue: expression);
                member.PrependChild(group);
                _changes.Add(RdlChange.InsertElement(target.Element, member, after));
                firstIndex = at;
            }

            Resize(axis, grown);
            _names.Add(name);
            return [.. _changes];
        }
        catch
        {
            Rollback();
            throw;
        }
    }

    /// <summary>
    /// Deletes the group around body row (column) <paramref name="index"/>, its nearest one. Alone, its members take
    /// its place (a grouped leaf, such as the details, becomes a static one); refused when it has a header cell, which
    /// its rows would lose. With its rows (columns), they go with it, as Delete row does for one; refused when that is
    /// every row, when a cell spans across its edge, or when the group is all of a group around it. <paramref name="veto"/>
    /// says no about the group's name (expressions that use it as a scope) and the report items that would go.
    /// <paramref name="named"/>: that group of the axis instead of the nearest one.
    /// </summary>
    public IReadOnlyList<RdlChange> DeleteGroup(TablixAxis axis, int index, bool withRows, Func<string, IReadOnlyList<XmlElement>, string?>? veto = null, string? named = null)
    {
        IReadOnlyList<RdlTablixMember> leaves = Leaves(axis);
        CheckIndex(axis, index, leaves.Count);
        string what = axis == TablixAxis.Row ? "row" : "column";
        RdlTablixMember group = (named is not null ? FindGroup(named, out _) : NearestGroup(leaves[index]))
            ?? throw new TablixEditException($"{Capital(what)} {index + 1} of {_item.Name} is in no group.");
        string name = group.GroupName!;

        if (!withRows)
        {
            if (Child(group.Element, "TablixHeader") is not null)
                throw new TablixEditException($"The group {name} has a header cell: alone, its {what}s would have one header fewer than the others. Delete it with its {what}s.");
            if (veto?.Invoke(name, []) is { } reason) throw new TablixEditException(reason);

            Begin();
            try
            {
                if (group.IsLeaf)
                {
                    foreach (XmlElement grouping in Elements(group.Element).Where(e => e.LocalName is "Group" or "SortExpressions").ToList())
                        _changes.Add(RdlChange.RemoveElement(grouping));
                }
                else
                {
                    foreach (RdlTablixMember child in group.Children)
                        _changes.Add(RdlChange.InsertElement(group.Element, RdlItems.Unindented(child.Element), after: false));
                    _changes.Add(RdlChange.RemoveElement(group.Element));
                }
                return [.. _changes];
            }
            catch
            {
                Rollback();
                throw;
            }
        }

        int first = IndexOf(leaves, FirstLeaf(group)), last = IndexOf(leaves, LastLeaf(group));
        if (last - first + 1 == leaves.Count)
            throw new TablixEditException($"The group {name} holds every {what} of {_item.Name}: a tablix keeps at least one.");
        RdlTablixMember removed = group;
        while (removed.Parent is { } around && around.Children.Count == 1)
        {
            if (!around.IsStatic)
                throw new TablixEditException($"The group {name} is all of the group {around.GroupName}: delete that one with its {what}s instead.");
            removed = around;
        }

        IReadOnlyList<IReadOnlyList<RdlTablixCell>> rows = _tablix.Rows;
        var items = new List<XmlElement>();
        foreach (RdlTablixCell cell in rows.SelectMany(r => r).Where(c => c.CellContents is not null))
        {
            (int start, int span) = axis == TablixAxis.Row ? (cell.Row, cell.RowSpan) : (cell.Column, cell.ColSpan);
            int end = start + span - 1;
            bool inside = start >= first && end <= last, outside = end < first || start > last;
            if (!inside && !outside)
                throw new TablixEditException($"A cell spans {what}s {start + 1} to {end + 1}, across the edge of the group {name}: its {what}s cannot be deleted with it.");
            if (inside) items.AddRange(ItemsUnder(cell.CellContents));
        }
        items.AddRange(ItemsUnder(removed.Element));
        if (veto?.Invoke(name, items) is { } refusal) throw new TablixEditException(refusal);

        Begin();
        try
        {
            // Sizes read first: the model reads the body live, and would miss the rows already removed.
            IReadOnlyList<string> sizes = axis == TablixAxis.Row ? _tablix.RowHeights : _tablix.ColumnWidths;
            double shrunk = 0;
            for (int i = first; i <= last; i++) shrunk += Inches(sizes[i]);
            if (axis == TablixAxis.Row)
            {
                List<XmlElement> elements = RowElements();
                for (int r = first; r <= last; r++) _changes.Add(RdlChange.RemoveElement(elements[r]));
            }
            else
            {
                foreach (IReadOnlyList<RdlTablixCell> row in rows)
                    for (int c = first; c <= last && c < row.Count; c++)
                        _changes.Add(RdlChange.RemoveElement(row[c].Element));
                List<XmlElement> elements = ColumnElements();
                for (int c = first; c <= last; c++) _changes.Add(RdlChange.RemoveElement(elements[c]));
            }
            _changes.Add(RdlChange.RemoveElement(removed.Element));
            Resize(axis, -shrunk);
            return [.. _changes];
        }
        catch
        {
            Rollback();
            throw;
        }
    }

    // A new body row (column) at `at`, sized and styled as `reference`; returns its size.
    private string InsertLine(TablixAxis axis, IReadOnlyList<IReadOnlyList<RdlTablixCell>> rows, RdlTablixCell?[,] owners, int reference, int at, string? firstValue) =>
        axis == TablixAxis.Row ? InsertRow(rows, owners, reference, at, firstValue) : InsertColumn(rows, owners, reference, at);

    private static double Inches(string size) => RdlSize.TryParse(size, out RdlSize parsed) ? parsed.Inches : 0;
}
