using System.Text.RegularExpressions;
using System.Xml;
using D365KnowledgeBase.Reports;
using D365SSRSTool.Core.Design;

namespace D365SSRSTool.Core.ViewModels;

/// <summary>Editing: report items added to the design and removed from it, each one undo step.</summary>
public sealed partial class DesignViewModel
{
    /// <summary>The names of the kinds of item <see cref="AddItem(string)"/> adds (<see cref="AddableKind.All"/>).</summary>
    public static IReadOnlyList<string> AddableKinds { get; } = [.. AddableKind.All.Select(k => k.Name)];

    // Where Add puts an item: a container and a place in it; or the cell of a textbox, in its place (Replaced).
    internal sealed record AddTarget(DropPlace Place, RdlReportItem? Replaced);

    /// <summary>
    /// Adds a report item of <paramref name="kind"/> (<see cref="AddableKinds"/>): into the selected rectangle, in place of
    /// the selected textbox of a tablix cell, else beside the selected item (just below it; the tablix of a selected group,
    /// row or column), else at the top left of the band selected, or of the body (what shows data goes below what is there:
    /// it would cover it). A band the item reaches past grows to hold it. Named <c>Kind1</c>, <c>Kind2</c>... after the
    /// names the report already uses, then selected. A kind that shows data, or another report, asks for it first
    /// (<see cref="ItemRequested"/>, <see cref="TableRequested"/>). Returns why it was refused, or null.
    /// </summary>
    public string? AddItem(string kind)
    {
        if (Document is not { } document) return Refuse("Open a report first.");
        if (AddableKind.Find(kind) is not { } adding) return Refuse($"{kind} cannot be added here.");
        if (TargetFor(document, adding, out string? refusal) is not { } target) return Refuse(refusal!);
        if (adding.IsTablix || adding.Inputs.Length > 0) return AskFor(document, adding, target);

        string name = UniqueName(document, adding.Stem);
        bool inCell = target.Replaced is not null;
        string grown = AddMade(document, target, RdlItems.New(document.Xml, target.Place.Container.NamespaceURI, adding.Name, name,
                                                              inCell ? null : Format(target.Place.Top, "in"), inCell ? null : Format(target.Place.Left, "in")));
        Status = $"Added {adding.Name} {name} to {target.Place.Where}{InPlaceOf(target)}.{grown}";
        return null;
    }

    // Where a new item goes for the selection; null, with why, when it cannot go there.
    private AddTarget? TargetFor(RdlDocument document, AddableKind kind, out string? refusal)
    {
        refusal = null;
        if (document.Version == RdlSchemaVersion.Rdl2005) return FailTarget("This design uses the RDL 2005 schema: items are added to 2008 designs and later.", out refusal);
        if (!kind.FitsIn(document.Version)) return FailTarget("Indicators came with RDL 2010; this design uses the 2008 schema.", out refusal);

        LayoutBox? selected = SelectionItem is { } item ? Layout?.Find(item) : null;
        AddTarget? target;
        if (selected is { InCell: true, Item: { Kind: not "Rectangle" } cell })
        {
            if (cell.Kind != "Textbox" || _selection.Count != 1 || kind.Name == "Textbox")
                return FailTarget($"{cell.Name} fills a tablix cell: select the tablix or the body to add beside it.", out refusal);
            if (kind.IsTablix)
                return FailTarget($"{cell.Name} fills a tablix cell: add a rectangle there first, then {kind.Phrase} into it.", out refusal);
            if (ReadElsewhere(document, [cell.Element]) is { } read) return FailTarget(read, out refusal);
            target = new AddTarget(CellPlace(cell), cell);
        }
        else
        {
            DropPlace? place = null;
            if (Layout is { } layout && selected is not null)
            {
                if (selected.Item.Kind == "Rectangle") place = TopOf(document, layout, selected.Item.Element, kind);
                else if (selected.Item.Element.ParentNode?.ParentNode is XmlElement parent)
                {
                    RdlSize.TryParse(selected.Item.Top ?? "0in", out RdlSize top);
                    RdlSize.TryParse(selected.Item.Height ?? "0in", out RdlSize height);
                    RdlSize.TryParse(selected.Item.Left ?? "0in", out RdlSize left);
                    place = PlaceIn(document, layout, parent, left.Inches, Math.Ceiling((top.Inches + Math.Abs(height.Inches) + Snap) / Snap) * Snap);
                }
            }
            if (Layout is { } drawn && TargetBand is { } band) place ??= TopOf(document, drawn, band, kind);
            if (place is null) return FailTarget("This design has no body to add to.", out refusal);
            target = new AddTarget(place, null);
        }

        if ((kind.IsDataRegion || kind.IsSubreport) && AreaOf(target.Place) is var area && area != RdlArea.Body)
            return FailTarget($"SSRS takes no data region or subreport in the {new LayoutBand(area, default).Title.ToLowerInvariant()}: "
                              + $"select the body, or an item in it, to add {kind.Phrase}.", out refusal);
        return kind.HasGroups && DetailsRefusal(target.Place, char.ToUpperInvariant(kind.Phrase[0]) + kind.Phrase[1..]) is { } details
            ? FailTarget(details, out refusal)
            : target;
    }

    // The top left corner of a container; for what shows data or a report, below everything in it when something is there
    // already: such an item covers what it is put on, and prints over it.
    private DropPlace? TopOf(RdlDocument document, DesignLayout layout, XmlElement container, AddableKind kind)
    {
        DropPlace? place = PlaceIn(document, layout, container, 0, 0);
        if (place is null || !(kind.IsDataRegion || kind.IsSubreport)) return place;
        List<LayoutRect> taken = [.. layout.Boxes.Where(b => b.Item.Element.ParentNode?.ParentNode == container).Select(b => b.Rect.Normalized)];
        return taken.Any(r => r.X < place.Origin.X + kind.Width && r.Y < place.Origin.Y + kind.Height)
            ? place with { Top = Math.Ceiling((taken.Max(r => r.Bottom) - place.Origin.Y + Snap) / Snap) * Snap }
            : place;
    }

    // The cell of an item as a place: an item there has no position or size of its own.
    private static DropPlace CellPlace(RdlReportItem item) =>
        new((XmlElement)item.Element.ParentNode!, $"the cell of {item.Name}", default, item, 0, 0);

    // Why nothing with groups of its own (a tablix, a chart with a category) can go to a place: it is in a details group,
    // whose rows are single records. The server refuses such a report ("a detail member with inner members").
    private static string? DetailsRefusal(DropPlace place, string what) =>
        GroupsAround(place.Scope).FirstOrDefault(g => RdlItems.Child(g, "GroupExpressions") is null) is { } details
            ? $"{what} groups its data, and {place.Where} is in the details group {details.GetAttribute("Name")}, one row for each record: SSRS takes none there. Put it in a row of another group, or outside the tablix."
            : null;

    // The groups an item is in: those of its tablix cell's row and column, then those around that tablix.
    private static IEnumerable<XmlElement> GroupsAround(RdlReportItem? item)
    {
        for (RdlReportItem? x = item; CellOf(x) is { } cell; x = cell.Tablix)
            foreach (TablixAxis axis in new[] { TablixAxis.Row, TablixAxis.Column })
            {
                IReadOnlyList<RdlTablixMember> leaves = TablixLines.Leaves(cell.Tablix, axis);
                int index = axis == TablixAxis.Row ? cell.Row : cell.Column;
                if (index >= leaves.Count) continue;
                for (XmlNode? node = leaves[index].Element; node is XmlElement { LocalName: "TablixMember" or "TablixMembers" } member; node = node.ParentNode)
                    if (member.LocalName == "TablixMember" && RdlItems.Child(member, "Group") is { } group) yield return group;
            }
    }

    // The band a place is in.
    private static RdlArea AreaOf(DropPlace place) =>
        place.Scope?.Area ?? (Enum.TryParse(place.Container.LocalName, out RdlArea area) ? area : RdlArea.Body);

    // Puts a new item where it was to go, its band grown to hold it, one undo step with what it needed first (the picture
    // it shows, embedded), and selects it. Returns what grew, for the status.
    private string AddMade(RdlDocument document, AddTarget target, XmlElement element, IReadOnlyList<RdlChange>? needed = null)
    {
        string name = element.GetAttribute("Name");
        List<RdlChange> changes = target.Replaced is { } replaced
            ? [.. needed ?? [], RdlChange.InsertElement(replaced.Element, element, after: true), RdlChange.RemoveElement(replaced.Element)]
            : [.. needed ?? [], AddTo(document, target.Place.Container, element)];
        string grown = target.Replaced is null ? Grow(changes, [element]) : string.Empty;       // in a cell, it is as large as the cell
        Do(new DesignEdit($"{name} added", changes));
        SelectedItem = Document?.FindItem(name);
        return grown;
    }

    private static string InPlaceOf(AddTarget target) => target.Replaced is null ? string.Empty : ", in its place (Undo brings it back)";

    private static AddTarget? FailTarget(string reason, out string? refusal)
    {
        refusal = reason;
        return null;
    }

    // The item added to the container's ReportItems; a container with none yet gets them with the item, as one change.
    private static RdlChange AddTo(RdlDocument document, XmlElement container, XmlElement element)
    {
        XmlElement? items = RdlItems.Child(container, "ReportItems");
        if (items is not null) return RdlChange.AddElement(items, element);
        items = document.Xml.CreateElement("ReportItems", container.NamespaceURI);
        items.AppendChild(element);
        return RdlChange.AddElement(container, items);
    }

    /// <summary>
    /// Removes the items selected (none filling a tablix cell), or the tablix rows or columns selected, as one undo step.
    /// Refused while an expression outside them reads one (<c>ReportItems!Name</c>). A container left with no item loses
    /// its empty ReportItems too (RDL wants at least one).
    /// </summary>
    public string? RemoveSelected()
    {
        if (SelectedLines is { } lines) return DeleteInTablix(lines.Axis);
        if (Document is not { } document || _selection.Count == 0) return Refuse("Select an item on the design first.");
        foreach (RdlReportItem item in _selection)
        {
            if (Layout?.Find(item) is not { } box) return Refuse("Select an item on the design first.");
            if (box.InCell) return Refuse($"{item.Name} fills a tablix cell: a cell is never empty, edit its value instead.");
        }
        List<RdlReportItem> removed = _selection.ToList();
        if (ReadElsewhere(document, removed.Select(i => i.Element).ToList()) is { } reason) return Refuse(reason);

        var changes = new List<RdlChange>();
        foreach (IGrouping<XmlNode, RdlReportItem> siblings in removed.GroupBy(i => i.Element.ParentNode!))
        {
            var items = (XmlElement)siblings.Key;
            if (items.ChildNodes.OfType<XmlElement>().Count() == siblings.Count()) changes.Add(RdlChange.RemoveElement(items));
            else changes.AddRange(siblings.Select(item => RdlChange.RemoveElement(item.Element)));
        }

        SelectedItem = null;
        Do(new DesignEdit(removed.Count == 1 ? $"{removed[0].Name} removed" : $"{removed.Count} items removed", changes));
        Status = removed.Count == 1
            ? $"Removed {removed[0].Kind} {removed[0].Name}."
            : $"Removed {removed.Count} items: {string.Join(", ", removed.Select(i => i.Name))}.";
        return null;
    }

    /// <summary>
    /// Why the report items about to be removed cannot be: an expression outside them reads one (<c>ReportItems!Name</c>), or
    /// something else is toggled by it, repeats with it...; null when nothing does.
    /// </summary>
    private static string? ReadElsewhere(RdlDocument document, IReadOnlyList<XmlElement> items)
    {
        if (items.Count == 0) return null;
        List<XmlNode> texts = document.Xml.SelectNodes("//text()")!.Cast<XmlNode>().Where(t => !items.Any(i => IsUnder(t, i))).ToList();
        foreach (XmlElement item in items)
        {
            string name = item.GetAttribute("Name");
            var reference = new Regex(@"ReportItems\s*!\s*" + Regex.Escape(name) + @"\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (texts.FirstOrDefault(t => reference.IsMatch(t.Value ?? string.Empty)) is { } use)
                return $"{name} is read by {Describe(use)} (ReportItems!{name}): change that expression first.";
            if (RdlRenames.Naming(document.Xml, name).FirstOrDefault(e => !items.Any(i => IsUnder(e, i))) is { FirstChild: { } text } naming)
                return $"{name} is the {naming.LocalName} of {Describe(text)}: change that first.";
        }
        return null;
    }

    private static bool IsUnder(XmlNode node, XmlElement element)
    {
        for (XmlNode? n = node; n is not null; n = n.ParentNode)
            if (n == element) return true;
        return false;
    }

    // Where a text node sits, for a message: the report item around it, else its element.
    private static string Describe(XmlNode text)
    {
        for (XmlNode? n = text.ParentNode; n is not null; n = n.ParentNode)
            if (n is XmlElement { HasAttributes: true } e && e.GetAttribute("Name") is { Length: > 0 } name && e.ParentNode?.LocalName == "ReportItems")
                return $"{e.LocalName} {name}";
        return text.ParentNode?.LocalName ?? "the report";
    }

    // Kind1, Kind2...: the first not used by any named element but a field (items, groups, datasets share one
    // namespace; fields do not: Microsoft's designs name textboxes after them). With plainFirst, the name itself when
    // it is free (a field's name for its textbox).
    private static string UniqueName(RdlDocument document, string kind, bool plainFirst = false) =>
        UniqueName(UsedNames(document), kind, plainFirst);

    // The names the report uses, fields' aside (see UniqueName).
    private static HashSet<string> UsedNames(RdlDocument document) =>
        document.Xml.SelectNodes("//*[local-name() != 'Field']/@Name")!.Cast<XmlAttribute>().Select(a => a.Value).ToHashSet(StringComparer.OrdinalIgnoreCase);

    // A free name, taken: added to used, for several names given before any is in the report.
    private static string UniqueName(HashSet<string> used, string kind, bool plainFirst = false)
    {
        string name = kind;
        if (!plainFirst || used.Contains(name))
        {
            int n = 1;
            while (used.Contains(kind + n)) n++;
            name = kind + n;
        }
        used.Add(name);
        return name;
    }
}
