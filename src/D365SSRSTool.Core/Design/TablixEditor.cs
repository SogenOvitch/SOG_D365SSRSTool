using System.Globalization;
using System.Xml;
using D365KnowledgeBase.Reports;

namespace D365SSRSTool.Core.Design;

/// <summary>The two directions of a tablix: its body rows (the row hierarchy) or its body columns (the column hierarchy).</summary>
public enum TablixAxis
{
    Row,
    Column,
}

/// <summary>A tablix edit refused, for a reason the user can act on.</summary>
public sealed class TablixEditException(string message) : Exception(message);

/// <summary>
/// Body rows and columns of a tablix inserted and deleted as Visual Studio's designer does it, keeping in step the three
/// parts RDL holds: the body (<c>TablixColumns</c>, <c>TablixRows</c> and their cells, spans included), the member
/// hierarchy of that axis (one leaf member per body row or column, headers mirrored) and the tablix's own size. An
/// edit is a list of <see cref="RdlChange"/>, applied as made and undone in reverse order; a refused edit changes
/// nothing (<see cref="TablixEditException"/>).
/// </summary>
public sealed partial class TablixEditor
{
    private static readonly string[] CopiedMemberProperties = ["KeepWithGroup", "RepeatOnNewPage", "KeepTogether"];

    private readonly RdlReportItem _item;
    private readonly RdlTablix _tablix;
    private readonly XmlDocument _xml;
    private readonly string _ns;
    private readonly HashSet<string> _names;
    private readonly List<RdlChange> _changes = [];

    public TablixEditor(RdlDocument document, RdlReportItem tablix)
    {
        _item = tablix;
        _tablix = tablix.AsTablix() ?? throw new ArgumentException($"{tablix.Name} is not a tablix.", nameof(tablix));
        _xml = document.Xml;
        _ns = tablix.Element.NamespaceURI;
        _names = _xml.SelectNodes("//@Name")!.Cast<XmlAttribute>().Select(a => a.Value).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>The textboxes the last insert created, in order: the new body cells, then the new header cells.</summary>
    public List<string> Created { get; } = [];

    /// <summary>The body rows or columns.</summary>
    public int Count(TablixAxis axis) => axis == TablixAxis.Row ? _tablix.RowHeights.Count : _tablix.ColumnWidths.Count;

    /// <summary>The group around a body row or column: its nearest grouped member, itself included; null when none.</summary>
    public string? GroupOf(TablixAxis axis, int index)
    {
        IReadOnlyList<RdlTablixMember> leaves = Leaves(axis);
        CheckIndex(axis, index, leaves.Count);
        return NearestGroup(leaves[index])?.GroupName;
    }

    /// <summary>
    /// Inserts a body row (or column) before or after <paramref name="index"/>, with the height (width) of that one
    /// and new textboxes styled as its cells: beside its leaf member, in the same group (a grouped leaf, such as the
    /// details, gets two static members under it, its row and the new one); with <paramref name="outsideGroup"/>, beside
    /// the nearest group around it instead, kept with that group (<c>KeepWithGroup</c>) when it is a row.
    /// </summary>
    /// <param name="newIndex">Where the new row (column) is in the body.</param>
    /// <param name="named">A group of this axis: the new row goes last (first) inside it, or beside it, whatever <paramref name="index"/>.</param>
    public IReadOnlyList<RdlChange> Insert(TablixAxis axis, int index, bool after, bool outsideGroup, out int newIndex, string? named = null)
    {
        IReadOnlyList<RdlTablixMember> leaves = Leaves(axis);
        RdlTablixMember? target = named is null ? null : FindGroup(named, out _);
        if (target is not null) index = IndexOf(leaves, after ? LastLeaf(target) : FirstLeaf(target));
        CheckIndex(axis, index, leaves.Count);
        RdlTablixMember leaf = leaves[index];
        // The member the new one goes beside, whole: the group, or inside a named group its last (first) member (a row
        // of its own aside: the new one goes beside that row).
        RdlTablixMember? group = outsideGroup ? target ?? NearestGroup(leaf)
            : target is { IsLeaf: false } ? (after ? target.Children[^1] : target.Children[0])
            : null;
        if (!outsideGroup && group is { IsLeaf: true, IsStatic: true }) group = null;
        newIndex = group is null
            ? (after ? index + 1 : index)
            : (after ? IndexOf(leaves, LastLeaf(group)) + 1 : IndexOf(leaves, FirstLeaf(group)));
        IReadOnlyList<IReadOnlyList<RdlTablixCell>> rows = _tablix.Rows;
        RdlTablixCell?[,] owners = Owners(rows, Count(TablixAxis.Column));
        if (axis == TablixAxis.Row) CheckNoRowSpanAcross(rows, newIndex);

        Begin();
        try
        {
            string size;
            if (axis == TablixAxis.Row) size = InsertRow(rows, owners, index, newIndex);
            else size = InsertColumn(rows, owners, index, newIndex);

            if (group is not null)
            {
                RdlTablixMember boundary = after ? LastLeaf(group) : FirstLeaf(group);
                string? keepWithGroup = axis == TablixAxis.Row && !group.IsStatic ? (after ? "Before" : "After") : null;
                _changes.Add(RdlChange.InsertElement(group.Element, NewMember(PathFrom(group, boundary), keepWithGroup, null, repeats: keepWithGroup is not null && RepeatsBeside(group, after)), after));
            }
            else if (leaf.IsStatic)
            {
                _changes.Add(RdlChange.InsertElement(leaf.Element, NewMember([leaf], null, leaf), after));
            }
            else
            {
                // The grouped leaf keeps its group; its row becomes one of two static members under it.
                XmlElement existing = E("TablixMember"), added = E("TablixMember");
                XmlElement members = after ? E("TablixMembers", existing, added) : E("TablixMembers", added, existing);
                XmlElement? anchor = Elements(leaf.Element).LastOrDefault(e => e.LocalName is "Group" or "SortExpressions" or "TablixHeader");
                _changes.Add(anchor is null ? RdlChange.AddElement(leaf.Element, members) : RdlChange.InsertElement(anchor, members, after: true));
            }

            Resize(axis, RdlSize.TryParse(size, out RdlSize grown) ? grown.Inches : 0);
            return [.. _changes];
        }
        catch
        {
            Rollback();
            throw;
        }
    }

    /// <summary>
    /// Deletes body row (or column) <paramref name="index"/>, its leaf member, and the static members above it left
    /// with no other child; the tablix shrinks by its height (width). Refused for the only row, the last row of a group
    /// (that would delete the group), a row a cell spans into, or when <paramref name="veto"/> says no about the
    /// report items it would remove (the cells' and headers' items, outermost first).
    /// </summary>
    public IReadOnlyList<RdlChange> Delete(TablixAxis axis, int index, Func<IReadOnlyList<XmlElement>, string?>? veto = null)
    {
        IReadOnlyList<RdlTablixMember> leaves = Leaves(axis);
        CheckIndex(axis, index, leaves.Count);
        string what = axis == TablixAxis.Row ? "row" : "column";
        if (leaves.Count == 1) throw new TablixEditException($"{_item.Name} has no other {what}: a tablix keeps at least one.");

        RdlTablixMember removed = leaves[index];
        if (!removed.IsStatic)
            throw new TablixEditException($"{Capital(what)} {index + 1} is the only {what} of the group {removed.GroupName}: deleting it would delete the group.");
        while (removed.Parent is { } parent && parent.Children.Count == 1)
        {
            if (!parent.IsStatic)
                throw new TablixEditException($"{Capital(what)} {index + 1} is the only {what} of the group {parent.GroupName}: deleting it would delete the group.");
            removed = parent;
        }

        IReadOnlyList<IReadOnlyList<RdlTablixCell>> rows = _tablix.Rows;
        int columns = Count(TablixAxis.Column);
        RdlTablixCell?[,] owners = Owners(rows, columns);
        var items = new List<XmlElement>();
        if (axis == TablixAxis.Row)
        {
            for (int c = 0; c < columns; c++)
                if (owners[index, c] is { } owner && (owner.RowSpan > 1 || owner.Row != index))
                    throw new TablixEditException($"A cell spans rows {owner.Row + 1} to {owner.Row + owner.RowSpan}: row {index + 1} cannot be deleted alone.");
            foreach (RdlTablixCell cell in rows[index]) items.AddRange(ItemsUnder(cell.CellContents));
        }
        else
        {
            for (int r = 0; r < rows.Count; r++)
                if (owners[r, index] is { ColSpan: 1 } owner && owner.Row == r) items.AddRange(ItemsUnder(owner.CellContents));
        }
        items.AddRange(ItemsUnder(removed.Element));
        if (veto?.Invoke(items) is { } reason) throw new TablixEditException(reason);

        Begin();
        try
        {
            string size;
            if (axis == TablixAxis.Row)
            {
                size = _tablix.RowHeights[index];
                _changes.Add(RdlChange.RemoveElement(RowElements()[index]));
            }
            else
            {
                size = _tablix.ColumnWidths[index];
                for (int r = 0; r < rows.Count; r++)
                {
                    RdlTablixCell? owner = owners[r, index];
                    if (owner is { ColSpan: > 1 })
                    {
                        // The span loses a column: its last (empty) cell goes; the start row's span is one less.
                        _changes.Add(RdlChange.RemoveElement(rows[r][owner.Column + owner.ColSpan - 1].Element));
                        if (owner.Row == r)
                            Add(RdlChange.SetProperty(owner.CellContents, "ColSpan", owner.ColSpan == 2 ? null : (owner.ColSpan - 1).ToString(CultureInfo.InvariantCulture)));
                    }
                    else _changes.Add(RdlChange.RemoveElement(rows[r][index].Element));
                }
                _changes.Add(RdlChange.RemoveElement(ColumnElements()[index]));
            }
            _changes.Add(RdlChange.RemoveElement(removed.Element));
            Resize(axis, RdlSize.TryParse(size, out RdlSize shrunk) ? -shrunk.Inches : 0);
            return [.. _changes];
        }
        catch
        {
            Rollback();
            throw;
        }
    }

    /// <summary>
    /// Deletes several body rows (or columns) as one edit (<see cref="Delete(TablixAxis, int, Func{IReadOnlyList{XmlElement}, string?})"/>):
    /// all of them or none. <paramref name="veto"/> is asked once, about the items of all of them together.
    /// </summary>
    public IReadOnlyList<RdlChange> Delete(TablixAxis axis, IReadOnlyList<int> indexes, Func<IReadOnlyList<XmlElement>, string?>? veto = null)
    {
        if (indexes.Count == 1) return Delete(axis, indexes[0], veto);
        var all = new List<RdlChange>();
        var items = new List<XmlElement>();
        try
        {
            foreach (int index in indexes.OrderDescending())
                all.AddRange(Delete(axis, index, removed =>
                {
                    items.AddRange(removed);
                    return null;
                }));
            if (veto?.Invoke(items) is { } reason) throw new TablixEditException(reason);
            return all;
        }
        catch
        {
            _changes.Clear();                              // the last deletion's, undone below with the others
            for (int i = all.Count - 1; i >= 0; i--) all[i].Undo();
            throw;
        }
    }

    // A new body row as tall as the reference one, a textbox per column styled as the reference row's cell above it
    // (the first one showing firstValue, when given). A row of totals, by column, also keeps the reference's ColSpans.
    private string InsertRow(IReadOnlyList<IReadOnlyList<RdlTablixCell>> rows, RdlTablixCell?[,] owners, int reference, int at,
                             string? firstValue = null, IReadOnlyDictionary<int, Total>? totals = null)
    {
        string height = _tablix.RowHeights[reference];
        XmlElement cells = E("TablixCells");
        for (int c = 0; c < owners.GetLength(1); c++)
        {
            RdlTablixCell? like = owners[reference, c];
            if (totals is not null && like is not null && like.Column < c)
            {
                cells.AppendChild(E("TablixCell"));            // covered by the spanning cell before it
                continue;
            }
            Total? total = totals?.GetValueOrDefault(c);
            XmlElement contents = E("CellContents", NewTextbox(like?.Content, c == 0 ? firstValue : null, total));
            if (totals is not null && like is { ColSpan: > 1 }) contents.AppendChild(E("ColSpan", like.ColSpan.ToString(CultureInfo.InvariantCulture)));
            cells.AppendChild(E("TablixCell", contents));
        }
        XmlElement row = E("TablixRow", E("Height", height), cells);

        List<XmlElement> existing = RowElements();
        _changes.Add(at < existing.Count ? RdlChange.InsertElement(existing[at], row, after: false) : RdlChange.InsertElement(existing[^1], row, after: true));
        return height;
    }

    // A new body column as wide as the reference one. Each row gets a textbox styled as its cell in the reference
    // column (its total, when given by row), or, where a cell spans across the new column's place, an empty cell and one
    // more column of span.
    private string InsertColumn(IReadOnlyList<IReadOnlyList<RdlTablixCell>> rows, RdlTablixCell?[,] owners, int reference, int at,
                                IReadOnlyDictionary<int, Total>? totals = null)
    {
        string width = _tablix.ColumnWidths[reference];
        int columns = owners.GetLength(1);
        List<XmlElement> existing = ColumnElements();
        XmlElement column = E("TablixColumn", E("Width", width));
        _changes.Add(at < existing.Count ? RdlChange.InsertElement(existing[at], column, after: false) : RdlChange.InsertElement(existing[^1], column, after: true));

        for (int r = 0; r < rows.Count; r++)
        {
            RdlTablixCell? left = at > 0 ? owners[r, at - 1] : null;
            RdlTablixCell? right = at < columns ? owners[r, at] : null;
            XmlElement cell;
            if (left is not null && ReferenceEquals(left, right))
            {
                if (left.Row == r) Add(RdlChange.SetProperty(left.CellContents, "ColSpan", (left.ColSpan + 1).ToString(CultureInfo.InvariantCulture)));
                cell = E("TablixCell");
            }
            else cell = E("TablixCell", E("CellContents", NewTextbox(owners[r, reference]?.Content, total: totals?.GetValueOrDefault(r))));

            IReadOnlyList<RdlTablixCell> row = rows[r];
            _changes.Add(at < row.Count ? RdlChange.InsertElement(row[at].Element, cell, after: false) : RdlChange.InsertElement(row[^1].Element, cell, after: true));
        }
        return width;
    }

    // A static member with a header wherever the members of the path (outermost first) have one, nested one level
    // per header, so the new row has a header cell under each header of its neighbours (the outermost one showing
    // outerHeaderValue, when given; of a total, staticHeaders: the first header there is shows it, those inside it
    // their neighbour's constant text).
    private XmlElement NewMember(IReadOnlyList<RdlTablixMember> path, string? keepWithGroup, RdlTablixMember? copyFrom, string? outerHeaderValue = null, bool repeats = false,
                                 bool staticHeaders = false)
    {
        XmlElement? inner = null;
        List<RdlTablixMember> headers = [.. path.Where(m => Child(m.Element, "TablixHeader") is not null)];
        XmlElement outermost = staticHeaders && headers.Count > 0 ? headers[0].Element : path[0].Element;
        foreach (RdlTablixMember member in Enumerable.Reverse(headers))
        {
            string? value = member.Element == outermost ? outerHeaderValue : staticHeaders ? StaticHeader(member) : null;
            XmlElement header = E("TablixHeader", E("Size", member.HeaderSize ?? "1in"), E("CellContents", NewTextbox(member.HeaderContent, value)));
            inner = inner is null ? E("TablixMember", header) : E("TablixMember", header, E("TablixMembers", inner));
        }
        XmlElement top = inner ?? E("TablixMember");
        if (keepWithGroup is not null) top.AppendChild(E("KeepWithGroup", keepWithGroup));
        if (repeats) top.AppendChild(E("RepeatOnNewPage", "true"));
        if (copyFrom is not null)
            foreach (string name in CopiedMemberProperties)
                if (Child(copyFrom.Element, name) is { } property) top.AppendChild(E(name, property.InnerText));
        return top;
    }

    // A textbox as Visual Studio puts in a new cell, its style taken from the reference one (constant values only: an
    // expression may read fields out of the new cell's scope), empty unless a value is given. A total also takes the
    // expressions valid in any scope (D365's reports format and align their numbers by such) and, for want of a format
    // there, its field's.
    private XmlElement NewTextbox(RdlReportItem? reference, string? value = null, Total? total = null)
    {
        string name = NextName();
        Created.Add(name);
        XmlElement? like = reference?.Kind == "Textbox" ? reference.Element : null;
        XmlElement? paragraph = like is null ? null : Child(Child(like, "Paragraphs"), "Paragraph");
        XmlElement? run = paragraph is null ? null : Child(Child(paragraph, "TextRuns"), "TextRun");

        bool scopeFree = total is not null;
        XmlElement runStyle = ConstantCopy(Child(run, "Style"), scopeFree);
        if (total?.Format is { } format && Child(runStyle, "Format") is null) runStyle.AppendChild(E("Format", format));
        XmlElement box = E("Textbox",
            E("CanGrow", "true"),
            E("KeepTogether", "true"),
            E("Paragraphs", E("Paragraph",
                E("TextRuns", E("TextRun", E("Value", total?.Expression ?? value), runStyle)),
                ConstantCopy(Child(paragraph, "Style"), scopeFree))),
            like is not null ? ConstantCopy(Child(like, "Style"), scopeFree) : DefaultStyle());
        box.SetAttribute("Name", name);
        return box;
    }

    private XmlElement DefaultStyle()
    {
        XmlElement style = E("Style", E("Border", E("Style", "None")));
        foreach (string side in new[] { "Left", "Right", "Top", "Bottom" }) style.AppendChild(E("Padding" + side, "2pt"));
        return style;
    }

    // A copy of a style without its expressions (scopeFree: but those valid in any scope) and without whitespace (the
    // new element is indented when inserted).
    private XmlElement ConstantCopy(XmlElement? style, bool scopeFree = false)
    {
        if (style is null) return E("Style");
        var copy = (XmlElement)style.CloneNode(deep: true);
        foreach (XmlNode node in copy.SelectNodes(".//node()")!.Cast<XmlNode>().ToList())
        {
            if (node is XmlWhitespace or XmlSignificantWhitespace or XmlComment) node.ParentNode!.RemoveChild(node);
            else if (node is XmlElement element && !element.ChildNodes.OfType<XmlElement>().Any() && element.InnerText.TrimStart().StartsWith('=')
                     && !(scopeFree && IsScopeFree(element.InnerText.Trim())))
                element.ParentNode!.RemoveChild(element);
        }
        // Borders left with nothing in them go too.
        foreach (XmlElement empty in copy.SelectNodes(".//*")!.Cast<XmlElement>().Where(e => !e.HasChildNodes && e.LocalName is "Border" or "TopBorder" or "BottomBorder" or "LeftBorder" or "RightBorder").ToList())
            empty.ParentNode!.RemoveChild(empty);
        if (!copy.HasChildNodes) copy.IsEmpty = true;
        return copy;
    }

    private void Resize(TablixAxis axis, double inches)
    {
        string property = axis == TablixAxis.Row ? "Height" : "Width";
        if (inches == 0 || !RdlSize.TryParse(_item.Property(property) ?? string.Empty, out RdlSize size)) return;
        Add(RdlChange.SetProperty(_item.Element, property, SizeText.Format(Math.Max(0, size.Inches + inches), size.Unit)));
    }

    // Which cell holds each body position: the cell itself, or the cell spanning over it (rows and columns).
    private static RdlTablixCell?[,] Owners(IReadOnlyList<IReadOnlyList<RdlTablixCell>> rows, int columns)
    {
        var owners = new RdlTablixCell?[rows.Count, columns];
        foreach (RdlTablixCell cell in rows.SelectMany(r => r))
        {
            if (cell.CellContents is null) continue;          // covered by a spanning cell
            for (int r = cell.Row; r < Math.Min(rows.Count, cell.Row + cell.RowSpan); r++)
                for (int c = cell.Column; c < Math.Min(columns, cell.Column + cell.ColSpan); c++)
                    owners[r, c] = cell;
        }
        return owners;
    }

    private static void CheckNoRowSpanAcross(IReadOnlyList<IReadOnlyList<RdlTablixCell>> rows, int at)
    {
        foreach (RdlTablixCell cell in rows.SelectMany(r => r))
            if (cell.CellContents is not null && cell.RowSpan > 1 && cell.Row < at && cell.Row + cell.RowSpan > at)
                throw new TablixEditException($"A cell spans rows {cell.Row + 1} to {cell.Row + cell.RowSpan}: no row can be inserted between them.");
    }

    private IReadOnlyList<RdlTablixMember> Leaves(TablixAxis axis)
    {
        IReadOnlyList<RdlTablixMember> leaves = axis == TablixAxis.Row ? _tablix.RowLeaves : _tablix.ColumnLeaves;
        int count = Count(axis);
        string what = axis == TablixAxis.Row ? "rows" : "columns";
        if (leaves.Count != count)
            throw new TablixEditException($"{_item.Name} has {count} body {what} for {leaves.Count} leaf members: its {what} cannot be edited here.");
        return leaves;
    }

    private static void CheckIndex(TablixAxis axis, int index, int count)
    {
        if (index < 0 || index >= count)
            throw new ArgumentOutOfRangeException(nameof(index), index, $"The tablix has {count} body {(axis == TablixAxis.Row ? "rows" : "columns")}.");
    }

    private static RdlTablixMember? NearestGroup(RdlTablixMember member)
    {
        for (RdlTablixMember? m = member; m is not null; m = m.Parent)
            if (!m.IsStatic) return m;
        return null;
    }

    private static RdlTablixMember FirstLeaf(RdlTablixMember member) => member.IsLeaf ? member : FirstLeaf(member.Children[0]);

    private static RdlTablixMember LastLeaf(RdlTablixMember member) => member.IsLeaf ? member : LastLeaf(member.Children[^1]);

    private static int IndexOf(IReadOnlyList<RdlTablixMember> leaves, RdlTablixMember leaf)
    {
        for (int i = 0; i < leaves.Count; i++)
            if (leaves[i].Element == leaf.Element) return i;
        throw new InvalidOperationException("A leaf member was not found among the leaves.");
    }

    // The members from top down to leaf, both included.
    private static List<RdlTablixMember> PathFrom(RdlTablixMember top, RdlTablixMember leaf)
    {
        var path = new List<RdlTablixMember>();
        for (RdlTablixMember? m = leaf; m is not null; m = m.Parent)
        {
            path.Insert(0, m);
            if (m.Element == top.Element) break;
        }
        return path;
    }

    // The report items under an element (cells, headers), outermost first.
    private static IEnumerable<XmlElement> ItemsUnder(XmlElement? element) =>
        element is null
            ? []
            : element.SelectNodes(".//*[@Name]")!.Cast<XmlElement>()
                .Where(e => e.ParentNode is XmlElement { LocalName: "CellContents" or "ReportItems" });

    private List<XmlElement> RowElements() => Elements(Child(_tablix.Body, "TablixRows")).Where(e => e.LocalName == "TablixRow").ToList();

    private List<XmlElement> ColumnElements() => Elements(Child(_tablix.Body, "TablixColumns")).Where(e => e.LocalName == "TablixColumn").ToList();

    private string NextName()
    {
        int n = 1;
        while (_names.Contains("Textbox" + n)) n++;
        _names.Add("Textbox" + n);
        return "Textbox" + n;
    }

    private void Begin()
    {
        _changes.Clear();
        Created.Clear();
    }

    private void Add(RdlChange? change)
    {
        if (change is not null) _changes.Add(change);
    }

    private void Rollback()
    {
        for (int i = _changes.Count - 1; i >= 0; i--) _changes[i].Undo();
        _changes.Clear();
        Created.Clear();
    }

    private XmlElement E(string name, params object?[] content)
    {
        XmlElement element = _xml.CreateElement(name, _ns);
        foreach (object? part in content)
        {
            if (part is XmlNode node) element.AppendChild(node);
            else if (part is string text) element.AppendChild(_xml.CreateTextNode(text));
        }
        return element;
    }

    private IEnumerable<XmlElement> Elements(XmlElement? parent) =>
        parent is null ? [] : parent.ChildNodes.OfType<XmlElement>().Where(e => e.NamespaceURI == _ns);

    private XmlElement? Child(XmlElement? parent, string name) => Elements(parent).FirstOrDefault(e => e.LocalName == name);

    private static string Capital(string word) => char.ToUpperInvariant(word[0]) + word[1..];
}
