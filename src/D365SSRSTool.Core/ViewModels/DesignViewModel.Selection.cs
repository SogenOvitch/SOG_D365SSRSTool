using System.Xml;
using D365KnowledgeBase.Reports;
using D365SSRSTool.Core.Design;

namespace D365SSRSTool.Core.ViewModels;

/// <summary>How a click changes the selection: the item alone, in or out of it (Ctrl), or with its siblings up to it (Shift, outline).</summary>
public enum ItemSelection
{
    Only,
    Toggle,
    Range,
}

/// <summary>
/// Several items selected at once: <see cref="SelectedItems"/>, the one the panels show (<see cref="SelectedItem"/>)
/// last. Only items placed on their own join a selection of several: an item filling a tablix cell is selected alone,
/// and an item never sits in the selection with an item inside it (the one clicked last stays). Setting
/// <see cref="SelectedItem"/> selects that item alone.
/// </summary>
public sealed partial class DesignViewModel
{
    /// <summary>What the properties panel shows for a property whose value differs between the items selected.</summary>
    public const string Mixed = "(mixed)";

    private List<RdlReportItem> _selection = [];
    private bool _selectingMany;
    private readonly List<OutlineNode> _markedNodes = [];
    private List<(XmlElement Element, string Shown)> _outlineItems = [];        // the items and groups the outline was built from, in document order

    /// <summary>The items selected, <see cref="SelectedItem"/> last; empty when none is.</summary>
    public IReadOnlyList<RdlReportItem> SelectedItems => _selection;

    /// <summary>
    /// Selects <paramref name="item"/>: alone, in or out of the selection (<see cref="ItemSelection.Toggle"/>), or with
    /// its siblings from the item selected last (<see cref="ItemSelection.Range"/>, the outline's Shift+click). An item
    /// filling a tablix cell, or a selection holding one, is never joined: the item is then selected alone.
    /// </summary>
    public void Select(RdlReportItem item, ItemSelection how = ItemSelection.Only)
    {
        if (how == ItemSelection.Only || !Joinable(item) || !_selection.All(Joinable))
        {
            SetSelection([item]);
            return;
        }
        if (how == ItemSelection.Toggle && _selection.Any(s => s.Element == item.Element))
        {
            SetSelection(_selection.Where(s => s.Element != item.Element).ToList());
            return;
        }
        List<RdlReportItem> added = how == ItemSelection.Range && SelectedItem is { } anchor ? Siblings(anchor, item) : [item];
        SetSelection(Joined(_selection, added));
        TellSelection();
    }

    /// <summary>
    /// Selects the items placed on their own that lie wholly inside <paramref name="area"/> (inches on the design): the
    /// surface's rubber band. With <paramref name="add"/> (Ctrl), they join the selection. Returns how many it found.
    /// </summary>
    public int SelectArea(LayoutRect area, bool add = false)
    {
        if (Layout is not { } layout) return 0;
        LayoutRect band = area.Normalized;
        List<RdlReportItem> inside = layout.Boxes.Where(b => !b.InCell && Inside(b.Rect.Normalized, band)).Select(b => b.Item).ToList();
        inside = inside.Where(i => !inside.Any(o => o.Element != i.Element && IsUnder(i.Element, o.Element))).ToList();
        SetSelection(add && _selection.All(Joinable) ? Joined(_selection, inside) : inside);
        TellSelection();
        return inside.Count;
    }

    // "3 items selected: C, D, E." in the status bar when several are.
    private void TellSelection()
    {
        if (_selection.Count < 2) return;
        string names = string.Join(", ", _selection.Take(8).Select(i => i.Name)) + (_selection.Count > 8 ? $" and {_selection.Count - 8} more" : string.Empty);
        Status = $"{_selection.Count} items selected: {names}.";
    }

    // An item a selection of several takes: one placed on its own.
    private bool Joinable(RdlReportItem item) => Layout?.Find(item) is { InCell: false };

    // The selection with the items added last: an item kept out when it holds an added one or sits inside one.
    private static List<RdlReportItem> Joined(IEnumerable<RdlReportItem> selection, IReadOnlyList<RdlReportItem> added)
    {
        List<RdlReportItem> joined = selection.Where(s => !added.Any(a => a.Element == s.Element || IsUnder(a.Element, s.Element) || IsUnder(s.Element, a.Element)))
                                              .ToList();
        joined.AddRange(added);
        return joined;
    }

    // From one item to another in the same container, both included, in document order (the clicked one last); the
    // item alone when they are not siblings.
    private List<RdlReportItem> Siblings(RdlReportItem anchor, RdlReportItem item)
    {
        if (Document is null || anchor.Element.ParentNode != item.Element.ParentNode || anchor.Element == item.Element) return [item];
        List<XmlElement> siblings = item.Element.ParentNode!.ChildNodes.OfType<XmlElement>().ToList();
        int from = siblings.IndexOf(anchor.Element), to = siblings.IndexOf(item.Element);
        var range = siblings.GetRange(Math.Min(from, to), Math.Abs(to - from) + 1).ToHashSet();
        List<RdlReportItem> items = Document.AllItems().Where(i => range.Contains(i.Element) && i.Element != item.Element).ToList();
        items.Add(item);
        return items;
    }

    // The selection replaced; the last item becomes SelectedItem (the panels show it, or what the items share).
    private void SetSelection(List<RdlReportItem> items)
    {
        RdlReportItem? primary = items.Count == 0 ? null : items[^1];
        if (primary is not null && Document is { Sections.Count: > 1 } document)
        {
            // One section is shown and edited at a time: the items of the others leave the selection.
            ShowSectionOf(primary.Element);
            items = [.. items.Where(i => SectionOf(document, i.Element) == SectionIndex)];
        }
        if (primary is not null) ClearOtherThanItems();
        _selectingMany = true;
        try
        {
            _selection = items;
            SelectedItem = primary;
            ShowSelectionPanels();
        }
        finally
        {
            _selectingMany = false;
        }
        OnPropertyChanged(nameof(SelectedItems));
    }

    // Items, a page part, a group, tablix rows or columns: one kind is selected at a time.
    private void ClearOtherThanItems()
    {
        SelectedPart = null;
        SelectedGroup = null;
        SelectedLines = null;
    }

    // The outline marks the selection, the panels show the item selected or what several share.
    private void ShowSelectionPanels()
    {
        foreach (OutlineNode node in _markedNodes) node.IsInSelection = false;
        _markedNodes.Clear();
        if (_selection.Count > 1)
        {
            foreach (RdlReportItem item in _selection)
            {
                if (!_outlineByElement.TryGetValue(item.Element, out OutlineNode? node)) continue;
                for (OutlineNode? parent = node.Parent; parent is not null; parent = parent.Parent) parent.IsExpanded = true;
                node.IsInSelection = true;
                _markedNodes.Add(node);
            }
        }

        _fillingExpressions = true;
        try
        {
            ShowItem(SelectedItem);
        }
        finally
        {
            _fillingExpressions = false;
        }
    }

    // After an edit, undo or redo: the items and the group no longer in the design leave the selection.
    private void ShowSelectionAfterEdit()
    {
        if (SelectedGroup is { } group && (group.Member.IsStatic || !IsAttached(group.Member.Element)))
        {
            SelectedGroup = null;                          // shows nothing
            return;
        }
        if (SelectedLines is { } lines)
        {
            ShowLinesAfterEdit(lines);
            return;
        }
        List<RdlReportItem> kept = _selection.Where(i => IsAttached(i.Element)).ToList();
        if (kept.Count != _selection.Count) SetSelection(kept);
        else ShowSelectionPanels();
    }

    private static bool IsAttached(XmlNode node)
    {
        for (XmlNode? n = node; n is not null; n = n.ParentNode)
            if (n is XmlDocument) return true;
        return false;
    }

    // The outline built again when the edit added or removed items or bands: the nodes expanded stay expanded, a band folded stays folded.
    private void RefreshOutline(RdlDocument document)
    {
        if (OutlineItems(document).SequenceEqual(_outlineItems) && PartsOf(document).SequenceEqual(_outlineParts)) return;
        var expanded = _outlineByElement.Where(p => p.Value.IsExpanded).Select(p => p.Key).ToHashSet();
        var folded = Bands(Outline).Where(b => !b.IsExpanded).Select(b => (b.Parent?.Title, b.Title)).ToHashSet();

        Outline.Clear();
        _outlineByElement.Clear();
        _markedNodes.Clear();
        _selectedNode = null;
        BuildOutline(document);
        foreach (KeyValuePair<XmlElement, OutlineNode> pair in _outlineByElement) pair.Value.IsExpanded = expanded.Contains(pair.Key);
        foreach (OutlineNode band in Bands(Outline)) band.IsExpanded = !folded.Contains((band.Parent?.Title, band.Title));
    }

    // The section and band nodes: those without an item.
    private static IEnumerable<OutlineNode> Bands(IEnumerable<OutlineNode> nodes) =>
        nodes.Where(n => n.Item is null).SelectMany(n => Bands(n.Children).Prepend(n));

    // The properties several items share, each set on all of them by one edit; Mixed where their values differ.
    private IEnumerable<PropertyRow> SharedRows(IReadOnlyList<RdlReportItem> items)
    {
        const string General = "General", Text = "Text", Style = "Style";
        List<string> kinds = items.Select(i => i.Kind).Distinct(StringComparer.Ordinal).ToList();
        yield return new PropertyRow(General, "Kind", string.Join(", ", kinds));
        yield return new PropertyRow(General, "Name", $"{items.Count} items: {string.Join(", ", items.Select(i => i.Name))}");

        List<XmlElement> elements = items.Select(i => i.Element).ToList();
        if (items.All(Joinable))
            foreach (string name in new[] { "Top", "Left", "Width", "Height" })
                yield return Shared(General, name, elements, name, size: true, expression: false);

        // Textboxes: the font of all their text runs, the alignment of all their paragraphs.
        if (items.All(i => i.Kind == "Textbox" && i.TextRuns.Count > 0))
        {
            List<XmlElement> runs = items.SelectMany(i => i.TextRuns).Select(r => r.Element).ToList();
            foreach (string name in new[] { "FontSize", "FontWeight", "Color", "Format" })
                yield return Shared(Text, name, runs, "Style/" + name, size: name == "FontSize", expression: true);
            List<XmlElement> paragraphs = runs.Select(r => r.ParentNode?.ParentNode).OfType<XmlElement>().Distinct().ToList();   // TextRun < TextRuns < Paragraph
            if (paragraphs.Count > 0) yield return Shared(Text, "TextAlign", paragraphs, "Style/TextAlign", size: false, expression: true);
        }

        foreach (string name in new[] { "BackgroundColor", "VerticalAlign", "PaddingLeft", "PaddingRight", "PaddingTop", "PaddingBottom" })
            yield return Shared(Style, name, elements, "Style/" + name, size: name.StartsWith("Padding", StringComparison.Ordinal), expression: true);
    }

    private static PropertyRow Shared(string group, string name, IReadOnlyList<XmlElement> owners, string path, bool size, bool expression)
    {
        List<string> values = owners.Select(o => RdlItems.PathText(o, path) ?? string.Empty).Distinct(StringComparer.Ordinal).ToList();
        return new PropertyRow(group, name, values.Count == 1 ? values[0] : Mixed)
            { Owner = owners[0], Owners = owners, Path = path, IsSize = size, AllowsExpression = expression };
    }

}
