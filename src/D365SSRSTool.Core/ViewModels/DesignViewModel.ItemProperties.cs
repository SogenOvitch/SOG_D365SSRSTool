using System.Text.RegularExpressions;
using System.Xml;
using D365KnowledgeBase.Reports;
using D365SSRSTool.Core.Design;

namespace D365SSRSTool.Core.ViewModels;

/// <summary>
/// What an item does on the page rather than how it looks: growing with its text, hiding repeated values, staying whole,
/// breaking the page, repeating headers, being hidden or toggled; and its name. The rows of the properties panel for one
/// item or for several, set on all of them.
/// </summary>
public sealed partial class DesignViewModel
{
    private StyleSuggestions? _styles;

    /// <summary>The fonts of this computer, proposed for a text's font; set by the app.</summary>
    public IReadOnlyList<string> InstalledFonts { get; set; } = [];

    // Read again after each edit: what the design uses comes first.
    private StyleSuggestions Styles => _styles ??= new StyleSuggestions(Document!, InstalledFonts);

    // A row of a style property under an element (or several): its list, whether it is a size or a color.
    private PropertyRow StyleRow(string group, string title, string name, IReadOnlyList<XmlElement> owners, string value) =>
        new(group, title, value)
        {
            Owner = owners.Count > 0 ? owners[0] : null, Owners = owners.Count > 1 ? owners : null, Path = "Style/" + name, AllowsExpression = true,
            IsSize = name == "FontSize" || name.StartsWith("Padding", StringComparison.Ordinal),
            IsColor = name is "Color" or "BackgroundColor",
            Choices = RdlStyle.ValuesOf(name),
            Suggestions = Styles.For(name),
        };

    private PropertyRow StyleRow(string group, string title, string name, XmlElement? owner, RdlStyle style) =>
        StyleRow(group, title, name, owner is null ? [] : [owner], style.Raw(name) ?? string.Empty);

    // The rows below the item's own: what all of them have. RDL 2005 names most of these otherwise: none there.
    private IEnumerable<PropertyRow> BehaviourRows(IReadOnlyList<RdlReportItem> items)
    {
        const string Text = "Text", Pages = "Pages", Visibility = "Visibility";
        if (Document is not { Version: >= RdlSchemaVersion.Rdl2008 }) yield break;
        List<XmlElement> elements = [.. items.Select(i => i.Element)];

        PropertyRow Switch(string group, string name) => new(group, name, Common(elements.Select(e => ItemProperties.IsTrue(e, name) ? "true" : "false")))
            { Choices = Booleans, Set = text => SetSwitch(items, name, text == "true") };

        if (All("Textbox"))
        {
            yield return Switch(Text, "CanGrow");
            yield return Switch(Text, "CanShrink");
            string hides = Common(elements.Select(e => RdlItems.PathText(e, "HideDuplicates")?.Trim() ?? string.Empty));
            List<string> scopes = Scopes(items);
            if (scopes.Count > 0 || hides.Length > 0)
                yield return new PropertyRow(Text, "HideDuplicates", hides) { Choices = scopes, Set = text => SetHideDuplicates(items, text) };
        }

        if (All("Tablix", "Rectangle", "Chart", "GaugePanel", "Map"))
            yield return new PropertyRow(Pages, "PageBreak", Common(elements.Select(ItemProperties.PageBreak)))
                { Choices = ItemProperties.PageBreaks, Set = text => SetPageBreak(items, text.Length == 0 ? "None" : text) };
        if (All("Textbox", "Rectangle", "Tablix", "Subreport")) yield return Switch(Pages, "KeepTogether");
        if (All("Tablix"))
        {
            yield return Switch(Pages, "RepeatColumnHeaders");
            yield return Switch(Pages, "RepeatRowHeaders");
        }

        yield return new PropertyRow(Visibility, "Hidden", Common(elements.Select(e => RdlItems.PathText(e, "Visibility/Hidden") ?? string.Empty)))
            { Suggestions = Booleans, Set = text => SetVisibility(items, "Hidden", text) };
        yield return new PropertyRow(Visibility, "ToggleItem", Common(elements.Select(e => RdlItems.PathText(e, "Visibility/ToggleItem") ?? string.Empty)))
            { Suggestions = TogglesOf(items), Set = text => SetVisibility(items, "ToggleItem", text) };

        bool All(params string[] kinds) => items.All(i => kinds.Contains(i.Kind));
    }

    private string? SetSwitch(IReadOnlyList<RdlReportItem> items, string name, bool on)
    {
        List<RdlChange> changes = [.. items.Where(i => ItemProperties.IsTrue(i.Element, name) != on).Select(i => ItemProperties.Set(i.Element, name, on ? "true" : null)).OfType<RdlChange>()];
        if (changes.Count == 0) return null;
        Do(new DesignEdit($"{name} of {SelectionTitle()}", changes));
        if (on && name is "RepeatColumnHeaders" or "RepeatRowHeaders")
        {
            string axis = name == "RepeatColumnHeaders" ? "column" : "row", hierarchy = name == "RepeatColumnHeaders" ? "TablixColumnHierarchy" : "TablixRowHierarchy";
            List<string> without = [.. items.Where(i => RdlItems.Child(i.Element, hierarchy)?.SelectSingleNode(".//*[local-name()='TablixHeader']") is null).Select(i => i.Name)];
            if (without.Count > 0)
                Status += $" {string.Join(", ", without)} {(without.Count == 1 ? "has" : "have")} no {axis} headers: this repeats those of a matrix"
                          + (axis == "column" ? "; the header row of a table repeats by its own RepeatOnNewPage (select the row)." : ".");
        }
        return null;
    }

    private string? SetPageBreak(IReadOnlyList<RdlReportItem> items, string location)
    {
        List<RdlChange> changes = [.. items.Select(i => ItemProperties.SetPageBreak(i.Element, location)).OfType<RdlChange>()];
        if (changes.Count > 0) Do(new DesignEdit($"PageBreak of {SelectionTitle()}", changes));
        NotePageBreakIgnored(items);
        return null;
    }

    private string? SetHideDuplicates(IReadOnlyList<RdlReportItem> items, string scope)
    {
        List<RdlChange> changes = [.. items.Select(i => ItemProperties.Set(i.Element, "HideDuplicates", scope.Length == 0 ? null : scope)).OfType<RdlChange>()];
        if (changes.Count > 0) Do(new DesignEdit($"HideDuplicates of {SelectionTitle()}", changes));
        return null;
    }

    private string? SetVisibility(IReadOnlyList<RdlReportItem> items, string name, string text)
    {
        text = text.Trim();
        if (name == "ToggleItem" && text.Length > 0)
        {
            if (!TextboxNames().Contains(text, StringComparer.Ordinal))
                return Refuse($"{text} is no textbox of this report: the toggle item is a textbox that shows or hides the item.");
            if (!TogglesOf(items).Contains(text, StringComparer.Ordinal))
                return Refuse($"{text} cannot show or hide {SelectionTitle()}: a toggle item is outside what it hides, in the same band and in no group the item is not in.");
        }
        string path = "Visibility/" + name;
        List<RdlChange> changes = [.. items.Select(i => text.Length == 0 ? Removed(new SlotTarget(i.Element, path)) : RdlChange.SetProperty(i.Element, path, text)).OfType<RdlChange>()];
        if (changes.Count > 0) Do(new DesignEdit($"{name} of {SelectionTitle()}", changes));
        NotePageBreakIgnored(items);
        return null;
    }

    // An item another one shows or hides: SSRS renders it without its page break.
    private void NotePageBreakIgnored(IReadOnlyList<RdlReportItem> items)
    {
        if (items.FirstOrDefault(i => ItemProperties.PageBreak(i.Element) != "None" && RdlItems.PathText(i.Element, "Visibility/ToggleItem") is { Length: > 0 }) is { } item)
            Status = $"{item.Name} has a page break and a toggle item: SSRS ignores the page break of an item a textbox shows or hides.";
    }

    // The textboxes SSRS takes as toggle item of all these items: in the same band, not in them, in no group they are not in
    // (a table's header cell outside its groups can toggle an item beside the table).
    private List<string> TogglesOf(IReadOnlyList<RdlReportItem> items)
    {
        List<(XmlElement Element, RdlArea Area, HashSet<string> Around)> hidden = [.. items.Select(i => (i.Element, i.Area, Around(i)))];
        return [.. Document!.AllItems().Where(i => i.Kind == "Textbox" && hidden.All(h => i.Area == h.Area && !IsUnder(i.Element, h.Element) && Around(i).IsSubsetOf(h.Around)))
                                       .Select(i => i.Name).OrderBy(n => n, StringComparer.OrdinalIgnoreCase)];
    }

    // The scopes all these items share, for repeated values: the groups around them and their dataset; none outside a tablix.
    private List<string> Scopes(IReadOnlyList<RdlReportItem> items)
    {
        if (items.Any(i => DataRegionOf(i)?.Kind != "Tablix")) return [];
        List<HashSet<string>> each = [.. items.Select(i =>
        {
            HashSet<string> around = Around(i);
            if (i.DataSetName is { } dataSet) around.Add(dataSet);
            return around;
        })];
        return [.. each[0].Where(s => each.All(e => e.Contains(s))).OrderBy(s => s, StringComparer.OrdinalIgnoreCase)];
    }

    // The groups an item is repeated by, those of the data regions around too.
    private static HashSet<string> Around(RdlReportItem item)
    {
        var around = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (RdlReportItem? inside = item; inside?.Parent is { } parent; inside = parent)
        {
            if (!parent.IsDataRegion) continue;
            // A header cell: the members around it. A body cell: those of its row and its column.
            for (XmlNode? n = inside.Element.ParentNode; n is not null && n != parent.Element; n = n.ParentNode)
                if (n is XmlElement { LocalName: "TablixMember" } member) Add(RdlItems.Child(member, "Group"));
            if (parent.AsTablix() is not { } tablix || inside.Element.ParentNode?.ParentNode is not XmlElement { LocalName: "TablixCell" } cell) continue;
            if (tablix.Rows.SelectMany(r => r).FirstOrDefault(c => c.Element == cell) is not { } at) continue;
            foreach (RdlTablixMember? leaf in new[] { tablix.RowLeaves.ElementAtOrDefault(at.Row), tablix.ColumnLeaves.ElementAtOrDefault(at.Column) })
                for (RdlTablixMember? m = leaf; m is not null; m = m.Parent)
                    if (!m.IsStatic) Add(m.Group);
        }
        return around;

        void Add(XmlElement? group)
        {
            if (group?.GetAttribute("Name") is { Length: > 0 } name) around.Add(name);
        }
    }

    /// <summary>
    /// Renames an item: the expressions reading it (<c>ReportItems!Name</c>, a data region's name given as a scope) and
    /// what names it (a toggle item, an interactive sort, a report item it repeats with) are changed with it, one undo step.
    /// Returns why it was refused, or null.
    /// </summary>
    public string? RenameItem(RdlReportItem item, string name)
    {
        if (Document is not { } document) return Refuse("Open a report first.");
        name = name.Trim();
        string old = item.Name;
        if (name == old) return null;
        if (!Identifier.IsMatch(name)) return Refuse($"\"{name}\" is not a name: a letter first, then letters, digits or _.");
        if (!name.Equals(old, StringComparison.OrdinalIgnoreCase) && UsedNames(document).Contains(name))
            return Refuse($"{name} is already the name of an item, a group or a dataset of this report.");

        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [old] = name };
        List<RdlChange> changes = [RdlChange.SetName(item.Element, name)!];
        changes.AddRange(_uses.Select(u => RdlChange.SetText(u.Element, RdlRenames.InExpression(u.Text, names, _ => item.IsDataRegion))).OfType<RdlChange>());
        changes.AddRange(RdlRenames.Naming(document.Xml, old).Select(e => RdlChange.SetText(e, name)).OfType<RdlChange>());
        Do(new DesignEdit($"{old} renamed {name}", changes));
        int references = changes.Count - 1;
        Status = $"Renamed {old} to {name}" + (references == 0 ? "." : $": {references} reference{(references == 1 ? "" : "s")} to it changed too.");
        return null;
    }
}
