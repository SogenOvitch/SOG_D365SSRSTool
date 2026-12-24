using System.Text.RegularExpressions;
using System.Xml;
using D365KnowledgeBase.Reports;
using D365SSRSTool.Core.Design;

namespace D365SSRSTool.Core.ViewModels;

/// <summary>
/// Copy, cut and paste of the items selected, through the clipboard's text (<see cref="ReportItemsClip"/>): within a
/// design, between designs and between reports. A paste is one undo step; the names it would repeat are numbered
/// anew, and the expressions inside the items follow them.
/// </summary>
public sealed partial class DesignViewModel
{
    /// <summary>How far a paste into the container the items came from lands from them (and from an earlier paste).</summary>
    public const double PasteOffset = 0.125;

    private const string DataRegions = "local-name()='Tablix' or local-name()='Chart' or local-name()='GaugePanel' or local-name()='Map' " +
                                       "or local-name()='List' or local-name()='Table' or local-name()='Matrix' or local-name()='CustomReportItem'";

    private static readonly Regex TrailingDigits = new("[0-9]+$", RegexOptions.CultureInvariant);

    // The report and design shown, as a clip names where it came from.
    private string SourceName => $"{Report?.Name}/{SelectedDesign?.Name}";

    /// <summary>
    /// The items selected as clipboard text (<see cref="ReportItemsClip"/>), each with its place from their top left; an
    /// item filling a tablix cell goes at its cell's size. Null, the reason in <see cref="Status"/>, when none is selected.
    /// </summary>
    public string? CopySelection()
    {
        if (Document is not { } document || Layout is not { } layout || _selection.Count == 0)
            return RefuseNull("Select an item on the design first.");
        List<LayoutBox> boxes = _selection.Select(layout.Find).OfType<LayoutBox>().ToList();
        if (boxes.Count != _selection.Count) return RefuseNull("Select an item on the design first.");

        double left = boxes.Min(b => b.Rect.Normalized.X), top = boxes.Min(b => b.Rect.Normalized.Y);
        List<ClipItem> items = boxes.Select(b => new ClipItem((XmlElement)b.Item.Element.CloneNode(deep: true), b.Rect.X - left, b.Rect.Y - top,
                                                              b.InCell ? b.Rect.Width : null, b.InCell ? b.Rect.Height : null)).ToList();
        (string container, LayoutRect origin) = SourceContainer(layout, boxes[0]);
        var clip = new ReportItemsClip(document.NamespaceUri, SourceName, container, left - origin.X, top - origin.Y, items);
        Status = $"Copied {Names(_selection)}.";
        return clip.ToText();
    }

    /// <summary>Copies the items selected (<see cref="CopySelection"/>), then removes them; copied only when they cannot be removed.</summary>
    public string? CutSelection()
    {
        List<RdlReportItem> cut = _selection.ToList();
        if (CopySelection() is not { } text) return null;
        if (RemoveSelected() is { } refused)
        {
            Status = $"Copied, not cut: {refused}";
            return text;
        }
        Status = $"Cut {Names(cut)}.";
        return text;
    }

    /// <summary>
    /// Pastes the items of clipboard text (<see cref="CopySelection"/>), one undo step, then selects them. At a point
    /// (the design's menu): their top left there, in the rectangle there, else the band. Without one (Ctrl+V): into the
    /// rectangle selected, else beside the item selected (in its container), else the band selected, else where they were
    /// copied from when that is this design, else the body; at the place they had (in another container, moved up and left
    /// as far as it takes to fit), <see cref="PasteOffset"/> further down and right while an item pasted or copied sits
    /// where the first would land. A band they reach past grows to hold them. Onto a tablix cell's item (the point, or the
    /// item selected), one item takes its place. Refused when the items read a dataset, parameter, image or item the report
    /// has not, or would put a data region where SSRS takes none. Returns why it was refused, or null.
    /// </summary>
    public string? Paste(string? text, double? x = null, double? y = null)
    {
        if (Document is not { } document || Layout is not { } layout) return Refuse("Open a report first.");
        if (document.Version == RdlSchemaVersion.Rdl2005) return Refuse("This design uses the RDL 2005 schema: items are added to 2008 designs and later.");
        if (ReportItemsClip.Parse(text) is not { } clip) return Refuse("The clipboard holds no report items copied in this tool.");
        if (clip.RdlNamespace != document.NamespaceUri)
            return Refuse($"The items were copied from a design of another RDL schema ({clip.RdlNamespace}); this one uses {document.NamespaceUri}.");

        // Onto a tablix cell's item (not a rectangle): the item pasted takes its place.
        LayoutBox? cell = x is { } cellX && y is { } cellY ? layout.HitTest(cellX, cellY, 0)
            : _selection is [var only] ? layout.Find(only) : null;
        if (cell is { InCell: true } && cell.Item.Kind != "Rectangle") return PasteIntoCell(document, clip, cell.Item);

        string? refusal;
        DropPlace? place = x is { } atX && y is { } atY ? PasteAt(document, layout, atX, atY, out refusal) : PasteTarget(document, layout, clip, out refusal);
        if (place is null) return Refuse(refusal!);
        if (Lacking(document, clip) is { } lacking) return Refuse(lacking);
        if (DataRegionRefusal(place, clip) is { } misplaced) return Refuse(misplaced);
        if (x is null && Cascade(layout, place, clip) is var shift and > 0) place = place with { Left = place.Left + shift, Top = place.Top + shift };

        // The copies, in this document, named anew where their names are taken.
        List<XmlElement> elements = clip.Items.Select(i => RdlItems.Unindented((XmlElement)document.Xml.ImportNode(i.Element, deep: true))).ToList();
        foreach (XmlElement element in elements) DropDeclarations(element, document.Xml.DocumentElement!);
        Dictionary<string, string> renamed = Rename(document, elements);
        foreach (XmlElement element in elements) RdlRenames.Under(element, renamed);

        var changes = new List<RdlChange>();
        // On top of the items already in the container, in the order they were copied.
        int z = (RdlItems.Child(place.Container, "ReportItems")?.ChildNodes.OfType<XmlElement>() ?? []).Select(ZIndexOf).DefaultIfEmpty(-1).Max() + 1;
        for (int i = 0; i < elements.Count; i++)
        {
            ClipItem item = clip.Items[i];
            XmlElement element = elements[i];
            SetZIndex(element, z++);
            SetSize(element, "Left", place.Left + item.X);
            SetSize(element, "Top", place.Top + item.Y);
            if (item.Width is { } width) SetSize(element, "Width", width);
            if (item.Height is { } height) SetSize(element, "Height", height);
            changes.Add(AddTo(document, place.Container, element));
        }

        string grown = Grow(changes, elements);
        List<string> names = elements.Select(e => e.GetAttribute("Name")).ToList();
        Do(new DesignEdit(names.Count == 1 ? $"{names[0]} pasted" : $"{names.Count} items pasted", changes));
        var pasted = elements.ToHashSet();
        SetSelection(Document!.AllItems().Where(i => pasted.Contains(i.Element)).ToList());

        List<string> renames = renamed.Select(r => $"{r.Key} as {r.Value}").ToList();
        string more = renames.Count > 6 ? $" and {renames.Count - 6} more" : string.Empty;
        Status = $"Pasted {string.Join(", ", names)} into {place.Where}."
                 + (renames.Count == 0 ? string.Empty : $" Named anew: {string.Join(", ", renames.Take(6))}{more}.")
                 + grown;
        return null;
    }

    // One item pasted into a tablix cell in place of the cell's item (not a rectangle: items are pasted into that): sized
    // by its cell, named anew where its name is taken. Refused for several items, and as a paste and a removal are.
    private string? PasteIntoCell(RdlDocument document, ReportItemsClip clip, RdlReportItem replaced)
    {
        if (clip.Items.Count != 1)
            return Refuse($"{replaced.Name} fills a tablix cell, which holds one item: copy one item, or paste into a rectangle or on empty space.");
        if (Lacking(document, clip) is { } lacking) return Refuse(lacking);
        DropPlace place = CellPlace(replaced);
        if (DataRegionRefusal(place, clip) is { } misplaced) return Refuse(misplaced);
        List<XmlElement> gone = document.AllItems().Select(i => i.Element).Where(e => e == replaced.Element || IsUnder(e, replaced.Element)).ToList();
        if (ReadElsewhere(document, gone) is { } read) return Refuse(read);

        XmlElement element = RdlItems.Unindented((XmlElement)document.Xml.ImportNode(clip.Items[0].Element, deep: true));
        DropDeclarations(element, document.Xml.DocumentElement!);
        Dictionary<string, string> renamed = Rename(document, [element]);
        RdlRenames.Under(element, renamed);
        foreach (string size in new[] { "Top", "Left", "Width", "Height" })                 // the cell sizes it
            if (RdlItems.Child(element, size) is { } placed) element.RemoveChild(placed);

        string name = element.GetAttribute("Name");
        Do(new DesignEdit($"{name} pasted into a cell", [RdlChange.InsertElement(replaced.Element, element, after: true), RdlChange.RemoveElement(replaced.Element)]));
        SetSelection(Document!.AllItems().Where(i => i.Element == element).ToList());
        Status = $"Pasted {name} into the cell of {replaced.Name}, in its place (Undo brings it back)."
                 + (renamed.Count == 0 ? string.Empty : $" Named anew: {string.Join(", ", renamed.Select(r => $"{r.Key} as {r.Value}"))}.");
        return null;
    }

    // Where a paste at a point goes: the rectangle there, else the band.
    private DropPlace? PasteAt(RdlDocument document, DesignLayout layout, double x, double y, out string? refusal)
    {
        refusal = null;
        if (layout.Bands.FirstOrDefault(b => b.Rect.Contains(x, y)) is not { } band)
            return FailPlace("Paste on the page header, the body or the page footer.", out refusal);
        LayoutBox? hit = layout.HitTest(x, y, 0);
        return PlaceAt(document, layout, band, hit, x, y, out refusal);
    }

    // Where Ctrl+V puts the items: the rectangle selected, the container of the item selected, the band selected, where
    // they came from in this design, else the body; their top left where it was in the container they came from. In
    // another container they are moved up and left, as far as it takes to fit: a body item's place is far below a header.
    private DropPlace? PasteTarget(RdlDocument document, DesignLayout layout, ReportItemsClip clip, out string? refusal)
    {
        refusal = null;
        XmlElement? source = clip.Source != SourceName ? null
            : clip.Container.StartsWith("Rectangle:", StringComparison.Ordinal)
                ? document.FindItem(clip.Container["Rectangle:".Length..]) is { Kind: "Rectangle" } from ? from.Element : null
                : Enum.TryParse(clip.Container, out RdlArea area) ? BandElement(area) : null;
        DropPlace? In(XmlElement container)
        {
            DropPlace? place = PlaceIn(document, layout, container, Math.Max(0, clip.Left), Math.Max(0, clip.Top));
            if (place is null || container == source) return place;
            (double width, double height) = SizeOf(clip);
            static double Fitting(double at, double size, double room) => Math.Min(at, Math.Max(0, Math.Floor((room - size) / Snap) * Snap));
            return place with { Left = Fitting(place.Left, width, place.Origin.Width), Top = Fitting(place.Top, height, place.Origin.Height) };
        }

        if (_selection is [{ Kind: "Rectangle" } rectangle]) return In(rectangle.Element);
        if (SelectedItem?.Element.ParentNode?.ParentNode is XmlElement container && In(container) is { } beside) return beside;
        XmlElement? target = SelectedPart is null or DesignPart.Page ? source ?? BandElement(RdlArea.Body) : TargetBand;
        return target is not null && In(target) is { } placed ? placed : FailPlace("This design has no body to paste into.", out refusal);
    }

    // The room the items of a clip take together, from their top left.
    private static (double Width, double Height) SizeOf(ReportItemsClip clip)
    {
        static double Size(XmlElement item, string name) => RdlSize.TryParse(RdlItems.Child(item, name)?.InnerText ?? "0in", out RdlSize size) ? size.Inches : 0;
        return (clip.Items.Max(i => i.X + (i.Width ?? Size(i.Element, "Width"))), clip.Items.Max(i => i.Y + (i.Height ?? Size(i.Element, "Height"))));
    }

    // A container of the section shown as a place: a rectangle drawn on the design, or a band.
    private DropPlace? PlaceIn(RdlDocument document, DesignLayout layout, XmlElement container, double left, double top)
    {
        if (container.LocalName == "Rectangle")
            return document.AllItems().FirstOrDefault(i => i.Element == container) is { } rectangle && layout.Find(rectangle) is { } box
                ? new DropPlace(container, rectangle.Name, box.Rect.Normalized, rectangle, left, top)
                : null;
        return Enum.TryParse(container.LocalName, out RdlArea area) && BandElement(area) == container
               && layout.Bands.FirstOrDefault(b => b.Area == area) is { } band
            ? new DropPlace(container, band.Title, band.Rect, null, left, top)
            : null;
    }

    // The container an item was copied from, as a clip names it, and where it is on the design.
    private (string Name, LayoutRect Origin) SourceContainer(DesignLayout layout, LayoutBox box)
    {
        if (box.Item.Element.ParentNode?.ParentNode is XmlElement { LocalName: "Rectangle" } container && box.Item.Parent is { } rectangle
            && rectangle.Element == container && layout.Find(rectangle) is { } rectangleBox)
            return ("Rectangle:" + rectangle.Name, rectangleBox.Rect.Normalized);
        LayoutBand band = layout.Bands.FirstOrDefault(b => b.Area == box.Item.Area) ?? layout.Bands[0];
        return (band.Area.ToString(), band.Rect);
    }

    // How far down and right the items go: a step for each paste (or the items themselves) already where the first lands.
    private static double Cascade(DesignLayout layout, DropPlace place, ReportItemsClip clip)
    {
        ClipItem first = clip.Items[0];
        string kind = first.Element.LocalName;
        double shift = 0;
        for (int steps = 0; steps < 64; steps++, shift += PasteOffset)
        {
            double x = place.Origin.X + place.Left + first.X + shift, y = place.Origin.Y + place.Top + first.Y + shift;
            bool taken = layout.Boxes.Any(b => !b.InCell && b.Item.Kind == kind && b.Item.Element.ParentNode?.ParentNode == place.Container
                                               && Math.Abs(b.Rect.X - x) < 1e-6 && Math.Abs(b.Rect.Y - y) < 1e-6);
            if (!taken) break;
        }
        return shift;
    }

    // What the items read that the report has not: datasets, parameters (as the report data lists them: the report
    // element's, which the build writes into every design, else the design's own), embedded images, report items outside
    // them. Fields are not checked: a dataset of the same name may lack one.
    private string? Lacking(RdlDocument document, ReportItemsClip clip)
    {
        var items = document.AllItems().Select(i => i.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var copied = clip.Items.SelectMany(i => Named(i.Element)).Select(e => e.GetAttribute("Name")).ToHashSet(StringComparer.OrdinalIgnoreCase);

        var lacking = new List<string>();
        void Lack(string what)
        {
            if (!lacking.Contains(what, StringComparer.OrdinalIgnoreCase)) lacking.Add(what);
        }
        foreach (XmlElement element in clip.Items.SelectMany(i => i.Element.SelectNodes("descendant-or-self::*")!.Cast<XmlElement>()))
        {
            if (element.ChildNodes.OfType<XmlElement>().Any()) continue;
            string text = element.InnerText.Trim();
            if (element.LocalName == "DataSetName" && !_dataSetNames.ContainsKey(text)) Lack($"dataset {text}");
            if (element.LocalName == "Value" && element.ParentNode is XmlElement { LocalName: "Image" } image
                && image.ChildNodes.OfType<XmlElement>().FirstOrDefault(c => c.LocalName == "Source")?.InnerText.Trim() == "Embedded"
                && !RdlExpression.IsExpression(text) && !EmbeddedPictures().Any(i => i.Name.Equals(text, StringComparison.OrdinalIgnoreCase)))
                Lack($"image {text}");
            foreach (RdlReference reference in RdlExpression.References(text))
            {
                if (reference.Collection == "Parameters" && !_parameterNodes.ContainsKey(reference.Name)) Lack($"parameter {reference.Name}");
                if (reference.Collection == "ReportItems" && !items.Contains(reference.Name) && !copied.Contains(reference.Name)) Lack($"item {reference.Name}");
            }
        }
        return lacking.Count == 0
            ? null
            : $"Not pasted: the items read what this report has not: {string.Join(", ", lacking)}. Add {(lacking.Count == 1 ? "it" : "them")} first.";
    }

    // A data region in a page header or footer, or inside a data region on another dataset: refused, as for a table.
    private string? DataRegionRefusal(DropPlace place, ReportItemsClip clip)
    {
        List<XmlElement> regions = clip.Items.SelectMany(i => i.Element.SelectNodes($"descendant-or-self::*[{DataRegions}]")!.Cast<XmlElement>()).ToList();
        if (regions.Count == 0) return null;
        if (AreaOf(place) is var area && area != RdlArea.Body)
            return $"{regions[0].GetAttribute("Name")} is a data region: SSRS takes none in the {new LayoutBand(area, default).Title.ToLowerInvariant()}.";
        if (regions.FirstOrDefault(r => r.SelectSingleNode(".//*[local-name()='Group']") is not null) is { } grouped
            && DetailsRefusal(place, grouped.GetAttribute("Name")) is { } details)
            return details;
        if (ScopeDataSet(place.Scope) is not { } outer) return null;
        XmlElement? other = regions.FirstOrDefault(r => r.ChildNodes.OfType<XmlElement>().FirstOrDefault(c => c.LocalName == "DataSetName") is { } name
                                                        && !name.InnerText.Trim().Equals(outer, StringComparison.OrdinalIgnoreCase));
        return other is null
            ? null
            : $"{place.Where} is inside a data region on {outer}: {other.GetAttribute("Name")} there would read {outer} too. Paste it outside.";
    }

    // The names the copies would repeat, numbered anew (Textbox85 -> Textbox1...): items first, then groups, a group
    // named after its tablix (table4_Details_Group) following the tablix's new name. Returns old -> new.
    private static Dictionary<string, string> Rename(RdlDocument document, IReadOnlyList<XmlElement> elements)
    {
        HashSet<string> used = UsedNames(document);
        var renamed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        List<XmlElement> named = elements.SelectMany(Named).ToList();
        foreach (XmlElement element in named.Where(e => e.LocalName != "Group").Concat(named.Where(e => e.LocalName == "Group")))
        {
            string old = element.GetAttribute("Name");
            string? wanted = element.LocalName == "Group"
                ? renamed.Where(r => old.StartsWith(r.Key + "_", StringComparison.OrdinalIgnoreCase)).Select(r => r.Value + old[r.Key.Length..]).FirstOrDefault()
                : null;
            string name = wanted is not null && !used.Contains(wanted) ? wanted
                : !used.Contains(old) ? old
                : UniqueName(used, TrailingDigits.Replace(wanted ?? old, string.Empty) is { Length: > 0 } stem ? stem : element.LocalName);
            used.Add(name);
            if (!name.Equals(old, StringComparison.Ordinal))
            {
                renamed[old] = name;
                element.SetAttribute("Name", name);
            }
        }
        return renamed;
    }

    // The elements whose names share the report's one namespace: report items (in containers and cells) and groups.
    private static IEnumerable<XmlElement> Named(XmlElement item) =>
        item.SelectNodes("descendant-or-self::*[@Name]")!.Cast<XmlElement>()
            .Where(e => e == item || e.ParentNode is XmlElement { LocalName: "ReportItems" or "CellContents" } || e.LocalName == "Group");

    // The namespace declarations a copy carried that the report's root already makes (the RDL's own, rd:).
    private static void DropDeclarations(XmlElement element, XmlElement root)
    {
        foreach (XmlElement e in element.SelectNodes("descendant-or-self::*")!.Cast<XmlElement>())
        foreach (XmlAttribute declaration in e.Attributes.Cast<XmlAttribute>().Where(a => a.NamespaceURI == "http://www.w3.org/2000/xmlns/").ToList())
        {
            string prefix = declaration.Prefix == "xmlns" ? declaration.LocalName : string.Empty;
            if (root.GetNamespaceOfPrefix(prefix) == declaration.Value) e.Attributes.Remove(declaration);
        }
    }

    // A size of a copy not yet in the report: its text set, in the unit it already uses (inches for a new one).
    private static void SetSize(XmlElement item, string name, double inches)
    {
        XmlElement? element = RdlItems.Child(item, name);
        RdlSize.TryParse(element?.InnerText ?? "0in", out RdlSize size);
        string text = Format(Math.Max(0, inches), element is null ? "in" : size.Unit);
        if (element is null) RdlItems.Add(item.OwnerDocument, item.NamespaceURI, item, name, text);
        else element.InnerText = text;
    }


    private static string Names(IReadOnlyList<RdlReportItem> items) =>
        items.Count == 1 ? items[0].Name : $"{items.Count} items: {string.Join(", ", items.Select(i => i.Name))}";

    private string? RefuseNull(string reason)
    {
        Refuse(reason);
        return null;
    }
}
