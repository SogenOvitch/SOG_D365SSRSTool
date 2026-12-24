using System.Xml;

namespace D365SSRSTool.Core.Design;

/// <summary>The font of new text: family and size as RDL writes them (<c>Segoe UI</c>, <c>8pt</c>); null: the default.</summary>
public sealed record TextLook(string? FontFamily = null, string? FontSize = null)
{
    public static TextLook Default { get; } = new();
}

/// <summary>
/// New report items as Visual Studio's designer creates them: the properties it writes, in the order it writes them.
/// Shared by Add item, a field dropped onto the design and a dataset dropped as a table.
/// </summary>
public static class RdlItems
{
    /// <summary>The report items <see cref="New"/> creates: those that read no dataset.</summary>
    public static IReadOnlyList<string> Kinds { get; } = ["Textbox", "Rectangle", "Line"];

    /// <summary>
    /// A new item of <paramref name="kind"/> (<see cref="Kinds"/>) at <paramref name="top"/>, <paramref name="left"/>;
    /// without them, one that fills a tablix cell, which places and sizes it.
    /// </summary>
    public static XmlElement New(XmlDocument xml, string ns, string kind, string name, string? top, string? left)
    {
        (string, string)? at = top is null || left is null ? null : (top, left);
        void Place(XmlElement e, string height, string width) => RdlItems.Place(xml, ns, e, at, height, width);
        void Border(XmlElement e, string style) => RdlItems.Border(xml, ns, e, style);

        if (kind == "Textbox") return Textbox(xml, ns, name, string.Empty, TextLook.Default, bold: false, place: e => Place(e, "0.25in", "1in"));

        XmlElement item = xml.CreateElement(kind, ns);
        item.SetAttribute("Name", name);
        switch (kind)
        {
            case "Rectangle":
                Add(xml, ns, item, "KeepTogether", "true");
                Place(item, "1in", "2in");
                Border(item, "None");
                break;
            case "Line":
                Place(item, "0in", "2in");
                Border(item, "Solid");
                break;
            default:
                throw new ArgumentException($"{kind} is not created here: {string.Join(", ", Kinds)}.", nameof(kind));
        }
        return item;
    }

    /// <summary>
    /// An image of an inch: where it comes from and what it shows (an embedded image's name, an expression, an address),
    /// its MIME type when a field holds it. Without <paramref name="at"/> (top, left), one that fills a tablix cell.
    /// </summary>
    public static XmlElement Image(XmlDocument xml, string ns, string name, (string Source, string Value, string? MimeType, string Sizing) shows, (string Top, string Left)? at)
    {
        XmlElement item = xml.CreateElement("Image", ns);
        item.SetAttribute("Name", name);
        Add(xml, ns, item, "Source", shows.Source);
        Add(xml, ns, item, "Value", shows.Value);
        if (shows.MimeType is { } type) Add(xml, ns, item, "MIMEType", type);
        Add(xml, ns, item, "Sizing", shows.Sizing);
        Place(xml, ns, item, at, "1in", "1in");
        Border(xml, ns, item, "None");
        return item;
    }

    private static void Place(XmlDocument xml, string ns, XmlElement item, (string Top, string Left)? at, string height, string width)
    {
        if (at is not { } place) return;
        Add(xml, ns, item, "Top", place.Top);
        Add(xml, ns, item, "Left", place.Left);
        Add(xml, ns, item, "Height", height);
        Add(xml, ns, item, "Width", width);
    }

    private static void Border(XmlDocument xml, string ns, XmlElement item, string style) =>
        Add(xml, ns, Add(xml, ns, Add(xml, ns, item, "Style"), "Border"), "Style", style);

    /// <summary>
    /// A textbox filling a tablix cell (no position of its own) showing <paramref name="value"/>. A header cell is bold,
    /// ruled below and aligned to the bottom, as the header cells of D365's tables are.
    /// </summary>
    public static XmlElement CellTextbox(XmlDocument xml, string ns, string name, string value, TextLook look, bool header) =>
        Textbox(xml, ns, name, value, look, bold: header, place: null, header);

    /// <summary>An empty rectangle filling a tablix cell: items go into it, as into any other.</summary>
    public static XmlElement CellRectangle(XmlDocument xml, string ns, string name) => New(xml, ns, "Rectangle", name, null, null);

    private static XmlElement Textbox(XmlDocument xml, string ns, string name, string value, TextLook look, bool bold, Action<XmlElement>? place, bool ruled = false)
    {
        XmlElement item = xml.CreateElement("Textbox", ns);
        item.SetAttribute("Name", name);
        Add(xml, ns, item, "CanGrow", "true");
        Add(xml, ns, item, "KeepTogether", "true");
        XmlElement paragraph = Add(xml, ns, Add(xml, ns, item, "Paragraphs"), "Paragraph");
        XmlElement run = Add(xml, ns, Add(xml, ns, paragraph, "TextRuns"), "TextRun");
        Add(xml, ns, run, "Value", value);
        XmlElement runStyle = Add(xml, ns, run, "Style");
        if (look.FontFamily is { } family) Add(xml, ns, runStyle, "FontFamily", family);
        if (look.FontSize is { } size) Add(xml, ns, runStyle, "FontSize", size);
        if (bold) Add(xml, ns, runStyle, "FontWeight", "Bold");
        Add(xml, ns, paragraph, "Style");
        place?.Invoke(item);
        XmlElement style = Add(xml, ns, item, "Style");
        Add(xml, ns, Add(xml, ns, style, "Border"), "Style", "None");
        if (ruled)
        {
            Add(xml, ns, Add(xml, ns, style, "BottomBorder"), "Style", "Solid");
            Add(xml, ns, style, "VerticalAlign", "Bottom");
        }
        foreach (string side in new[] { "Left", "Right", "Top", "Bottom" }) Add(xml, ns, style, "Padding" + side, "2pt");
        return item;
    }

    /// <summary>The first child element of that name, in the parent's namespace; null when there is none.</summary>
    internal static XmlElement? Child(XmlElement? parent, string name) =>
        parent?.ChildNodes.OfType<XmlElement>().FirstOrDefault(c => c.LocalName == name && c.NamespaceURI == parent.NamespaceURI);

    /// <summary>The text of the element at a path under an element (<c>Top</c>, <c>Style/FontSize</c>); null when it is not set.</summary>
    internal static string? PathText(XmlElement? owner, string path)
    {
        XmlElement? element = owner;
        foreach (string name in path.Split('/')) element = Child(element, name);
        return element?.InnerText;
    }

    internal static XmlElement Add(XmlDocument xml, string ns, XmlElement parent, string child, string? text = null)
    {
        XmlElement e = xml.CreateElement(child, ns);
        if (text is not null) e.InnerText = text;
        parent.AppendChild(e);
        return e;
    }

    /// <summary>
    /// A copy of <paramref name="element"/> without the whitespace that indents its elements (kept in text): inserted, it is
    /// indented for where it goes (<see cref="RdlChange.AddElement"/>).
    /// </summary>
    internal static XmlElement Unindented(XmlElement element)
    {
        var copy = (XmlElement)element.CloneNode(deep: true);
        foreach (XmlNode node in copy.SelectNodes(".//node()")!.Cast<XmlNode>().ToList())
            if (node is XmlWhitespace or XmlSignificantWhitespace && node.ParentNode is XmlElement parent && parent.ChildNodes.OfType<XmlElement>().Any())
                parent.RemoveChild(node);
        return copy;
    }
}
