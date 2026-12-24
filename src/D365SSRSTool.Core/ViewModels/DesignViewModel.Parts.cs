using System.Xml;
using CommunityToolkit.Mvvm.ComponentModel;
using D365KnowledgeBase.Reports;
using D365SSRSTool.Core.Design;

namespace D365SSRSTool.Core.ViewModels;

/// <summary>
/// The page setup and the bands of the section shown (<see cref="SectionIndex"/>): selected from the outline or the
/// surface instead of items, their properties set from the panel, a band's height and the body's width dragged on the
/// surface, the page header and footer added and removed. One undo step each.
/// </summary>
public sealed partial class DesignViewModel
{
    private static readonly string[] Booleans = ["true", "false"];

    private readonly Dictionary<(int Section, DesignPart Part), OutlineNode> _partNodes = [];
    private List<(int Section, DesignPart Part)> _outlineParts = [];        // the parts the outline was built with

    /// <summary>
    /// The report section shown and edited, from 0: the first one, then the one of what is selected in the outline
    /// (<see cref="ShowSection"/>). D365's designs have one; Report Builder writes more.
    /// </summary>
    [ObservableProperty]
    public partial int SectionIndex { get; private set; }

    /// <summary>Shows a section on the surface, nothing selected any more when it was another one.</summary>
    public void ShowSection(int index)
    {
        if (Document is not { } document || index == SectionIndex || index < 0 || index >= document.Sections.Count) return;
        ClearSelection();
        SectionIndex = index;
        Layout = DesignLayout.Build(document.Sections[index]);
        Status = $"Section {index + 1} of {document.Sections.Count} of {SelectedDesign?.Name}.";
    }

    /// <summary>Selects the page setup or a band of a section, shown first.</summary>
    public void SelectPart(DesignPart part, int section)
    {
        ShowSection(section);
        SelectedPart = part;
    }

    // The section holding what gets selected (from the outline, a search, a use of a field) is the one shown.
    private void ShowSectionOf(XmlElement element)
    {
        if (Document is not { } document || SectionOf(document, element) is not (>= 0 and var index) || index == SectionIndex) return;
        SectionIndex = index;
        Layout = DesignLayout.Build(document.Sections[index]);
    }

    private static int SectionOf(RdlDocument document, XmlElement element)
    {
        IReadOnlyList<RdlSection> sections = document.Sections;
        for (int i = 0; i < sections.Count; i++)
            if (IsUnder(element, sections[i].Element)) return i;
        return -1;
    }

    /// <summary>The page setup or band selected; null when items are, or nothing. Selecting one clears the items selected.</summary>
    [ObservableProperty]
    public partial DesignPart? SelectedPart { get; set; }

    partial void OnSelectedPartChanged(DesignPart? value)
    {
        if (value is not null) SelectedGroup = null;
        if (value is not null) SelectedLines = null;
        if (value is not null && _selection.Count > 0) SetSelection([]);      // shows the part
        else ShowSelectionPanels();
    }

    /// <summary>
    /// The part a click at a point of the design (inches) selects: the band there, the gutter left of it included; the
    /// page beside or below the bands; nothing outside the page width (where <see cref="PageFit.Printable"/> ends).
    /// </summary>
    public DesignPart? PartAt(double x, double y)
    {
        if (Layout is not { } layout || x > layout.Fit.Printable) return null;
        LayoutBand? band = layout.Bands.FirstOrDefault(b => y >= b.Rect.Y && y < b.Rect.Bottom && x < b.Rect.Right);
        return band is not null ? PartOf(band.Area) : x < 0 ? null : DesignPart.Page;
    }

    /// <summary>Nothing selected any more (Escape): items, page part, group, tablix rows or columns. False when nothing was.</summary>
    public bool ClearSelection()
    {
        if (_selection.Count == 0 && SelectedPart is null && SelectedGroup is null && SelectedLines is null) return false;
        if (_selection.Count > 0) SetSelection([]);
        ClearOtherThanItems();
        return true;
    }

    public static string PartTitle(DesignPart part) => part switch
    {
        DesignPart.Page => "Page",
        DesignPart.PageHeader => "Page header",
        DesignPart.PageFooter => "Page footer",
        _ => "Body",
    };

    public static DesignPart PartOf(RdlArea area) => area switch
    {
        RdlArea.PageHeader => DesignPart.PageHeader,
        RdlArea.PageFooter => DesignPart.PageFooter,
        _ => DesignPart.Body,
    };

    /// <summary>The band of a part; null for the page.</summary>
    public LayoutBand? BandOf(DesignPart part) => Layout?.Bands.FirstOrDefault(b => PartOf(b.Area) == part && part != DesignPart.Page);

    private RdlSection? Section => Document?.Sections is { } sections && SectionIndex < sections.Count ? sections[SectionIndex] : null;

    private static XmlElement? PartElement(RdlSection section, DesignPart part) => part switch
    {
        DesignPart.Page => section.Page,
        DesignPart.PageHeader => section.PageHeader,
        DesignPart.PageFooter => section.PageFooter,
        _ => section.Body,
    };

    // The parts the outline shows: of each section, the page, then its bands.
    private static List<(int Section, DesignPart Part)> PartsOf(RdlDocument document) =>
        [.. document.Sections.SelectMany((section, index) => new[] { DesignPart.Page, DesignPart.PageHeader, DesignPart.Body, DesignPart.PageFooter }
            .Where(p => PartElement(section, p) is not null).Select(p => (index, p)))];

    private void AddPartNode(OutlineNode node, OutlineNode? section)
    {
        (section?.Children ?? Outline).Add(node);
        if (node.Part is { } part) _partNodes[(node.Section, part)] = node;
    }

    // The panels show the part: its properties, its RDL; the outline marks its node.
    private void ShowPart(DesignPart part)
    {
        if (Section is not { } section || PartElement(section, part) is not { } element) return;
        if (_partNodes.TryGetValue((SectionIndex, part), out OutlineNode? node))
        {
            _selectedNode = node;
            if (node.Parent is { } parent) parent.IsExpanded = true;
            node.IsSelected = true;
        }
        foreach (PropertyRow row in PartRows(section, part, element)) Properties.Add(row);
        // Its style in the bottom pane: a band's, or the page's (in 2005 the page is the report element, which has none).
        FillSlots(part != DesignPart.Page || section.Page != section.Element ? SlotCatalog.OfPart(element) : []);
        string xml = element.OuterXml;
        SelectedXml = xml.Length <= MaxXmlLength ? xml : xml[..MaxXmlLength] + $"{Environment.NewLine}... ({xml.Length:N0} characters, cut)";
    }

    private IEnumerable<PropertyRow> PartRows(RdlSection section, DesignPart part, XmlElement element)
    {
        const string General = "General", Page = "Page", Style = "Style";
        yield return new PropertyRow(General, "Kind", PartTitle(part));
        PageFit fit = Layout?.Fit ?? PageFit.Of(section);
        if (part == DesignPart.Page)
        {
            // Left out, a value takes the schema's default (page 8.5in x 11in, margins 0): empty sets the default back.
            foreach (string name in new[] { "PageWidth", "PageHeight", "LeftMargin", "RightMargin", "TopMargin", "BottomMargin" })
                yield return new PropertyRow(Page, name, RdlItems.Child(element, name)?.InnerText ?? "") { Owner = element, Path = name, IsSize = true };
            if (section.Page != section.Element)                     // 2008 on; in 2005 the body holds its columns
            {
                yield return new PropertyRow(Page, "Columns", RdlItems.Child(element, "Columns")?.InnerText ?? "") { Owner = element, Path = "Columns", IsCount = true };
                yield return new PropertyRow(Page, "ColumnSpacing", RdlItems.Child(element, "ColumnSpacing")?.InnerText ?? "")
                    { Owner = element, Path = "ColumnSpacing", IsSize = true };
            }
            yield return new PropertyRow(Page, "Width used", fit.Describe());
            yield break;
        }

        int items = section.Items.Count(i => PartOf(i.Area) == part);
        yield return new PropertyRow(General, "Items", items.ToString(System.Globalization.CultureInfo.InvariantCulture));
        yield return new PropertyRow(General, "Height", RdlItems.Child(element, "Height")?.InnerText ?? "")
            { Owner = element, Path = "Height", IsSize = true, RemoveWhenEmpty = false };
        if (part == DesignPart.Body)
        {
            // The body's width is the section's: every band is as wide.
            yield return new PropertyRow(General, "Width", section.Width ?? "") { Owner = section.Element, Path = "Width", IsSize = true, RemoveWhenEmpty = false };
            yield return new PropertyRow(General, "Width used", fit.Describe());
        }
        else
        {
            foreach (string name in new[] { "PrintOnFirstPage", "PrintOnLastPage" })
                yield return new PropertyRow(General, name, RdlItems.Child(element, name)?.InnerText ?? "") { Owner = element, Path = name, Choices = Booleans };
        }
        yield return new PropertyRow(Style, "BackgroundColor", RdlItems.PathText(element, "Style/BackgroundColor") ?? "")
            { Owner = element, Path = "Style/BackgroundColor", AllowsExpression = true };
    }

    // " The body is now 0.3in too wide for the page." after an edit of the page setup or a band, when it is.
    private string FitNote() => FitNote(Layout?.Fit);

    private static string FitNote(PageFit? fit) => fit is { Fits: false } ? $" {fit.Describe()} A page then spills across." : string.Empty;

    // The band new items go to with no item selected: the one selected, else the body.
    private XmlElement? TargetBand =>
        Section is { } section ? PartElement(section, SelectedPart is { } part && part != DesignPart.Page ? part : DesignPart.Body) : null;

    /// <summary>
    /// The bands of items just added, moved or sized made as high as they reach, and the body as wide: their changes join
    /// those of the edit, for one undo step. Visual Studio sizes them so at its next edit; when it is the page header, it
    /// also moves the body's items up by as much, to a negative Top the renderer refuses. Returns what to say after the
    /// edit's status; empty when everything fits.
    /// </summary>
    private string Grow(List<RdlChange> changes, IReadOnlyCollection<XmlElement> items)
    {
        if (Section is not { } section) return string.Empty;
        DesignLayout layout = DesignLayout.Build(section);
        List<LayoutBox> boxes = [.. layout.Boxes.Where(b => items.Any(i => IsUnder(b.Item.Element, i)))];
        if (boxes.Count == 0) return string.Empty;

        string? Enlarge(XmlElement owner, string name, double current, double needed)
        {
            if (needed <= current + 1e-6) return null;
            RdlSize.TryParse(RdlItems.Child(owner, name)?.InnerText ?? "0in", out RdlSize size);
            string text = SizeText.Format(needed, size.Unit, up: true);
            if (RdlChange.SetProperty(owner, name, text) is { } change) changes.Add(change);
            return text;
        }
        var grown = new List<(string What, string Size)>();
        foreach (LayoutBand band in layout.Bands)
        {
            List<LayoutBox> held = [.. boxes.Where(b => b.Item.Area == band.Area)];
            if (held.Count > 0 && BandElement(band.Area) is { } element
                && Enlarge(element, "Height", band.Rect.Height, held.Max(b => b.Rect.Normalized.Bottom) - band.Rect.Y) is { } height)
                grown.Add((band.Title, $"{height} high"));
        }
        string? width = Enlarge(section.Element, "Width", layout.Width, boxes.Max(b => b.Rect.Normalized.Right));
        if (width is not null) grown.Add((grown.Count == 0 ? "The body" : "the body", $"{width} wide"));
        if (grown.Count == 0) return string.Empty;

        string note = $" {grown[0].What} is now {grown[0].Size}" + string.Concat(grown.Skip(1).Select(g => $", and {g.What} {g.Size}"))
                      + (grown.Count > 1 ? "," : "") + (items.Count == 1 ? " to hold it." : " to hold them.");
        return width is null ? note : note + FitNote(PageFit.Of(section));
    }

    /// <summary>
    /// Grows or shrinks a band by a height in inches, and the body (the section) by a width: snapped to <see cref="Snap"/>,
    /// written in the unit used, one undo step. A band does not shrink past its items (where they already reach past it,
    /// not past where it is). Returns why it was refused, or null.
    /// </summary>
    public string? SizePart(DesignPart part, double width, double height)
    {
        if (Section is not { } section || Layout is not { } layout || part == DesignPart.Page || BandOf(part) is not { } band
            || PartElement(section, part) is not { } element)
            return Refuse("Select the page header, the body or the page footer first.");

        var changes = new List<RdlChange>();
        void Resize(XmlElement owner, string name, double current, double delta, double reach)
        {
            string? text = RdlItems.Child(owner, name)?.InnerText;
            RdlSize.TryParse(text ?? "0in", out RdlSize size);
            double floor = Math.Max(MinimumSize, Math.Min(reach, current));
            double inches = Math.Max(floor, Math.Round((current + delta) / Snap) * Snap);
            if (Math.Abs(inches - current) < 1e-9) return;
            if (RdlChange.SetProperty(owner, name, Format(inches, size.Unit)) is { } change)
                changes.Add(change);
        }

        if (height != 0) Resize(element, "Height", band.Rect.Height, height, LowestIn(layout, band).Reach);
        if (width != 0 && part == DesignPart.Body) Resize(section.Element, "Width", layout.Width, width, WidestIn(layout).Reach);
        if (changes.Count == 0) return null;

        SelectedPart = part;
        Do(new DesignEdit($"{(width != 0 && height != 0 ? "Size" : width != 0 ? "Width" : "Height")} of {PartTitle(part)}", changes));
        Status += FitNote();
        return null;
    }

    // The item that reaches furthest down a band, or across the body, and how far, in inches from its top or left; 0 without items.
    private static (string Item, double Reach) LowestIn(DesignLayout layout, LayoutBand band) =>
        Furthest(layout.Boxes.Where(b => b.Item.Area == band.Area), b => b.Rect.Normalized.Bottom - band.Rect.Y);

    private static (string Item, double Reach) WidestIn(DesignLayout layout) => Furthest(layout.Boxes, b => b.Rect.Normalized.Right);

    private static (string Item, double Reach) Furthest(IEnumerable<LayoutBox> boxes, Func<LayoutBox, double> reach) =>
        boxes.Where(b => !b.InCell).Select(b => (b.Item.Name, reach(b))).DefaultIfEmpty((string.Empty, 0)).MaxBy(b => b.Item2);

    // Why a size typed for the band selected cannot be: its items reach past it, and Visual Studio would move them (it
    // writes negative positions). One already too small may stay so, or grow a little. Null when it can.
    private string? TooSmallFor(DesignPart part, string name, RdlSize typed)
    {
        if (part == DesignPart.Page || name is not ("Height" or "Width") || Layout is not { } layout || BandOf(part) is not { } band) return null;
        ((string item, double reach), double current) = name == "Height" ? (LowestIn(layout, band), band.Rect.Height) : (WidestIn(layout), layout.Width);
        return typed.Inches >= Math.Min(reach, current) - 1e-6
            ? null
            : $"{name}: {item} reaches {SizeText.Format(reach, typed.Unit, up: true)} {(name == "Height" ? "down" : "across")}. Give at least that, or move it first.";
    }

    /// <summary>
    /// Adds a page header or footer, 1in high, printed on every page (Visual Studio's Add Page Header): one undo step.
    /// Returns why it was refused (there is one already), or null.
    /// </summary>
    public string? AddBand(DesignPart part)
    {
        if (Document is not { } document || Section is not { } section || section.Page is not { } page)
            return Refuse("Open a design first.");
        if (part is not (DesignPart.PageHeader or DesignPart.PageFooter)) return Refuse("Only a page header or a page footer can be added.");
        if (PartElement(section, part) is not null) return Refuse($"The design has a {PartTitle(part).ToLowerInvariant()} already.");

        XmlDocument xml = document.Xml;
        string ns = document.NamespaceUri;
        XmlElement band = xml.CreateElement(part == DesignPart.PageHeader ? "PageHeader" : "PageFooter", ns);
        RdlItems.Add(xml, ns, band, "Height", "1in");
        RdlItems.Add(xml, ns, band, "PrintOnFirstPage", "true");
        RdlItems.Add(xml, ns, band, "PrintOnLastPage", "true");

        // Where Visual Studio writes them: first in the page (the header before the footer); in 2005, around the body.
        RdlChange change;
        if (page == section.Element)
            change = RdlChange.InsertElement(section.Body, band, after: part == DesignPart.PageFooter);
        else if (part == DesignPart.PageFooter && section.PageHeader is { } header)
            change = RdlChange.InsertElement(header, band, after: true);
        else if (page.ChildNodes.OfType<XmlElement>().FirstOrDefault() is { } first)
            change = RdlChange.InsertElement(first, band, after: false);
        else
            change = RdlChange.AddElement(page, band);

        SelectedItem = null;
        Do(new DesignEdit($"{PartTitle(part)} added", [change]));
        SelectedPart = part;
        Status = $"Added a {PartTitle(part).ToLowerInvariant()}, 1in high, printed on every page.";
        return null;
    }

    /// <summary>
    /// Removes the page header or footer with its items: one undo step. Refused while an expression elsewhere reads
    /// one of its items (<c>ReportItems!Name</c>).
    /// </summary>
    public string? RemoveBand(DesignPart part)
    {
        if (Document is not { } document || Section is not { } section) return Refuse("Open a design first.");
        if (part is not (DesignPart.PageHeader or DesignPart.PageFooter)) return Refuse("Only the page header or the page footer can be removed.");
        if (PartElement(section, part) is not { } band) return Refuse($"The design has no {PartTitle(part).ToLowerInvariant()}.");

        List<XmlElement> items = document.AllItems().Select(i => i.Element).Where(e => IsUnder(e, band)).ToList();
        if (ReadElsewhere(document, items) is { } reason) return Refuse(reason);

        SelectedItem = null;
        SelectedPart = null;
        Do(new DesignEdit($"{PartTitle(part)} removed", [RdlChange.RemoveElement(band)]));
        Status = $"Removed the {PartTitle(part).ToLowerInvariant()}" + (items.Count == 0 ? "." : $" and its {items.Count} item(s). Undo brings them back.");
        return null;
    }
}
