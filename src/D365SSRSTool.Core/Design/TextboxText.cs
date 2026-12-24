using System.Xml;
using D365KnowledgeBase.Reports;

namespace D365SSRSTool.Core.Design;

/// <summary>
/// The text of a textbox as RDL holds it: paragraphs, each of one or more pieces (<c>TextRun</c>), a piece having its own
/// value, font and format. A piece whose <c>MarkupType</c> is <c>HTML</c> has its value read as HTML; one with a
/// <c>Label</c> is what Visual Studio calls a placeholder. Every edit is applied as made (<see cref="RdlChange"/>).
/// </summary>
public static class TextboxText
{
    /// <summary>The <c>MarkupType</c> of a piece whose value is HTML.</summary>
    public const string Html = "HTML";

    /// <summary>What names a piece: its paragraph, and its place in it when it is not alone there.</summary>
    public static string Title(RdlReportItem textbox, RdlTextRun run)
    {
        List<RdlTextRun> beside = [.. textbox.TextRuns.Where(r => r.Paragraph == run.Paragraph)];
        return $"Paragraph {run.Paragraph + 1}" + (beside.Count > 1 ? $", text {beside.FindIndex(r => r.Element == run.Element) + 1}" : string.Empty);
    }

    /// <summary>A new piece after another one, in its paragraph, or in a paragraph of its own after that; styled as the other.</summary>
    public static RdlChange Add(RdlTextRun after, string value, bool newParagraph, bool html, out XmlElement added)
    {
        XmlDocument xml = after.Element.OwnerDocument;
        string ns = after.Element.NamespaceURI;
        added = Piece(after.Element, value);
        if (html) RdlItems.Child(added, "Style")!.ParentNode!.InsertBefore(Markup(xml, ns), RdlItems.Child(added, "Style"));
        if (!newParagraph) return RdlChange.InsertElement(after.Element, added, after: true);

        // The other's paragraph, its alignment, indents and spacing, with this piece alone.
        var source = (XmlElement)after.Element.ParentNode!.ParentNode!;
        XmlElement paragraph = xml.CreateElement("Paragraph", ns);
        RdlItems.Add(xml, ns, paragraph, "TextRuns").AppendChild(added);
        foreach (XmlElement property in source.ChildNodes.OfType<XmlElement>().Where(e => e.LocalName != "TextRuns")) paragraph.AppendChild(RdlItems.Unindented(property));
        return RdlChange.InsertElement(source, paragraph, after: true);
    }

    /// <summary>Takes a piece away, with its paragraph when it is alone in it. Null for the only piece of a textbox, which it has to keep.</summary>
    public static RdlChange? Remove(RdlReportItem textbox, RdlTextRun run)
    {
        if (textbox.TextRuns.Count < 2) return null;
        bool alone = textbox.TextRuns.Count(r => r.Paragraph == run.Paragraph) == 1;
        return RdlChange.RemoveElement(alone ? (XmlElement)run.Element.ParentNode!.ParentNode! : run.Element);
    }

    /// <summary>
    /// Cuts a piece holding <paramref name="text"/> so that <paramref name="length"/> characters from <paramref name="start"/>
    /// are one of its own, styled as the rest; none selected: in two at that place.
    /// </summary>
    /// <param name="cut">The piece cut out; the one after the cut when none was selected.</param>
    public static IReadOnlyList<RdlChange> Split(XmlElement run, string text, int start, int length, out XmlElement cut)
    {
        string[] parts = [.. new[] { text[..start], text.Substring(start, length), text[(start + length)..] }.Where(p => p.Length > 0)];
        var changes = new List<RdlChange>();
        if (parts.Length > 0 && RdlChange.SetProperty(run, "Value", parts[0]) is { } first) changes.Add(first);
        List<XmlElement> pieces = [run];
        foreach (string part in parts.Skip(1))
        {
            XmlElement piece = Piece(run, part);
            changes.Add(RdlChange.InsertElement(pieces[^1], piece, after: true));
            pieces.Add(piece);
        }
        cut = start == 0 || pieces.Count == 1 ? pieces[0] : pieces[1];
        return changes;
    }

    // A piece with that value and the style of another one; not its label, its link or its markup.
    private static XmlElement Piece(XmlElement like, string value)
    {
        XmlDocument xml = like.OwnerDocument;
        XmlElement run = xml.CreateElement("TextRun", like.NamespaceURI);
        RdlItems.Add(xml, like.NamespaceURI, run, "Value", value);
        run.AppendChild(RdlItems.Child(like, "Style") is { } style ? RdlItems.Unindented(style) : xml.CreateElement("Style", like.NamespaceURI));
        return run;
    }

    private static XmlElement Markup(XmlDocument xml, string ns)
    {
        XmlElement markup = xml.CreateElement("MarkupType", ns);
        markup.InnerText = Html;
        return markup;
    }
}
