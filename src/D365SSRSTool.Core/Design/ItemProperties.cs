using System.Xml;
using D365KnowledgeBase.Reports;

namespace D365SSRSTool.Core.Design;

/// <summary>
/// Properties of a report item, or of a piece of its text, written directly under it (<c>CanGrow</c>, <c>PageBreak</c>, <c>Label</c>...),
/// each placed where Visual Studio's designer writes it among the item's elements. RDL takes them in any order: a
/// design saved by both tools changes only where it was edited.
/// </summary>
public static class ItemProperties
{
    /// <summary>What a page break on an item can be; <c>None</c> is no page break.</summary>
    public static IReadOnlyList<string> PageBreaks { get; } = ["None", "Start", "End", "StartAndEnd"];

    // What Visual Studio writes first in each kind of item, in its order; the position and the style come after.
    private static readonly Dictionary<string, string[]> Orders = new(StringComparer.Ordinal)
    {
        ["Textbox"] = ["CanGrow", "CanShrink", "KeepTogether", "Paragraphs", "DefaultName", "HideDuplicates"],
        ["Rectangle"] = ["ReportItems", "PageBreak", "KeepTogether"],
        ["Tablix"] = ["TablixCorner", "TablixBody", "TablixColumnHierarchy", "TablixRowHierarchy", "RepeatColumnHeaders", "RepeatRowHeaders",
                      "KeepTogether", "NoRowsMessage", "DataSetName", "PageBreak"],
        ["TextRun"] = ["Label", "Value", "ActionInfo", "ToolTip", "MarkupType"],
    };

    /// <summary>True when the property is set to true (<c>false</c> is the default of all of them).</summary>
    public static bool IsTrue(XmlElement item, string name) => string.Equals(RdlItems.PathText(item, name)?.Trim(), "true", StringComparison.OrdinalIgnoreCase);

    /// <summary>Sets the property, or takes it away when <paramref name="value"/> is null. Null when nothing changes.</summary>
    public static RdlChange? Set(XmlElement item, string name, string? value)
    {
        if (value is null || RdlItems.Child(item, name) is not null) return RdlChange.SetProperty(item, name, value!);
        XmlElement element = item.OwnerDocument.CreateElement(name, item.NamespaceURI);
        element.InnerText = value;
        return Place(item, element);
    }

    /// <summary>Where the item breaks the page (<see cref="PageBreaks"/>); <c>None</c> when it does not.</summary>
    public static string PageBreak(XmlElement item) => RdlItems.PathText(item, "PageBreak/BreakLocation")?.Trim() is { Length: > 0 } location ? location : "None";

    /// <summary>Sets where the item breaks the page; <c>None</c> takes the page break away with all it holds. Null when nothing changes.</summary>
    public static RdlChange? SetPageBreak(XmlElement item, string location)
    {
        XmlElement? existing = RdlItems.Child(item, "PageBreak");
        if (location == "None") return existing is null ? null : RdlChange.RemoveElement(existing);
        if (existing is not null) return RdlChange.SetProperty(item, "PageBreak/BreakLocation", location);
        XmlElement pageBreak = item.OwnerDocument.CreateElement("PageBreak", item.NamespaceURI);
        RdlItems.Add(item.OwnerDocument, item.NamespaceURI, pageBreak, "BreakLocation", location);
        return Place(item, pageBreak);
    }

    // After the last element Visual Studio writes before it, else first.
    private static RdlChange Place(XmlElement item, XmlElement element)
    {
        List<XmlElement> elements = [.. item.ChildNodes.OfType<XmlElement>()];
        string[] order = Orders.GetValueOrDefault(item.LocalName) ?? [];
        int at = Array.IndexOf(order, element.LocalName);
        if (at < 0 || elements.Count == 0) return RdlChange.AddElement(item, element);
        return elements.LastOrDefault(e => Array.IndexOf(order, e.LocalName) is int i and >= 0 && i < at) is { } before
            ? RdlChange.InsertElement(before, element, after: true)
            : RdlChange.InsertElement(elements[0], element, after: false);
    }
}
