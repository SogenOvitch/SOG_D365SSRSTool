using System.Globalization;
using System.Xml;

namespace D365SSRSTool.Core.Design;

/// <summary>
/// An item copied: its RDL (in the clip's own document), its place from the top left of the items copied with it
/// (inches; a line's start), and for an item that filled a tablix cell, the cell's size.
/// </summary>
public sealed record ClipItem(XmlElement Element, double X, double Y, double? Width = null, double? Height = null);

/// <summary>
/// Report items copied from a design, as the clipboard holds them (text: <see cref="ToText"/>, <see cref="Parse"/>): their RDL
/// namespace, the report and design they came from, the container of the first (<c>Body</c>, <c>PageHeader</c>,
/// <c>PageFooter</c> or <c>Rectangle:Name</c>) and where their top left was in it.
/// </summary>
public sealed class ReportItemsClip
{
    private const string ClipNamespace = "urn:d365ssrstool:report-items";

    public ReportItemsClip(string rdlNamespace, string source, string container, double left, double top, IReadOnlyList<ClipItem> items)
    {
        RdlNamespace = rdlNamespace;
        Source = source;
        Container = container;
        Left = left;
        Top = top;
        Items = items;
    }

    public string RdlNamespace { get; }

    /// <summary><c>Report/Design</c>: a paste into that design without a place puts the items back where they were, beside them.</summary>
    public string Source { get; }

    public string Container { get; }

    public double Left { get; }

    public double Top { get; }

    public IReadOnlyList<ClipItem> Items { get; }

    public string ToText()
    {
        var xml = new XmlDocument();
        XmlElement root = xml.CreateElement("ReportItems", ClipNamespace);
        xml.AppendChild(root);
        root.SetAttribute("Rdl", RdlNamespace);
        root.SetAttribute("Source", Source);
        root.SetAttribute("Container", Container);
        root.SetAttribute("Left", Number(Left));
        root.SetAttribute("Top", Number(Top));
        foreach (ClipItem item in Items)
        {
            XmlElement entry = xml.CreateElement("Item", ClipNamespace);
            entry.SetAttribute("X", Number(item.X));
            entry.SetAttribute("Y", Number(item.Y));
            if (item.Width is { } width) entry.SetAttribute("Width", Number(width));
            if (item.Height is { } height) entry.SetAttribute("Height", Number(height));
            entry.AppendChild(xml.ImportNode(item.Element, deep: true));
            root.AppendChild(entry);
        }
        return xml.OuterXml;
    }

    /// <summary>The clip a text holds; null when it holds none (other text, not XML).</summary>
    public static ReportItemsClip? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || !text.TrimStart().StartsWith('<')) return null;
        var xml = new XmlDocument { PreserveWhitespace = true, XmlResolver = null };
        try
        {
            xml.LoadXml(text);
        }
        catch (XmlException)
        {
            return null;
        }
        if (xml.DocumentElement is not { LocalName: "ReportItems", NamespaceURI: ClipNamespace } root) return null;

        var items = new List<ClipItem>();
        foreach (XmlElement entry in root.ChildNodes.OfType<XmlElement>().Where(e => e.LocalName == "Item" && e.NamespaceURI == ClipNamespace))
        {
            if (entry.ChildNodes.OfType<XmlElement>().FirstOrDefault() is not { } element) continue;
            items.Add(new ClipItem(element, Read(entry, "X") ?? 0, Read(entry, "Y") ?? 0, Read(entry, "Width"), Read(entry, "Height")));
        }
        return items.Count == 0
            ? null
            : new ReportItemsClip(root.GetAttribute("Rdl"), root.GetAttribute("Source"), root.GetAttribute("Container"),
                                  Read(root, "Left") ?? 0, Read(root, "Top") ?? 0, items);
    }

    private static string Number(double value) => value.ToString("R", CultureInfo.InvariantCulture);

    private static double? Read(XmlElement element, string attribute) =>
        double.TryParse(element.GetAttribute(attribute), NumberStyles.Float, CultureInfo.InvariantCulture, out double value) ? value : null;
}
