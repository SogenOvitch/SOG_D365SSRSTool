using System.Globalization;
using System.Xml;
using D365KnowledgeBase.Reports;
using D365SSRSTool.Core.Design;

namespace D365SSRSTool.Core.ViewModels;

/// <summary>What Arrange does to the items selected.</summary>
public enum Arrangement
{
    AlignLefts,
    AlignCenters,
    AlignRights,
    AlignTops,
    AlignMiddles,
    AlignBottoms,
    SameWidth,
    SameHeight,
    SameSize,
    SpaceAcross,
    SpaceDown,
    BringToFront,
    SendToBack,
}

/// <summary>
/// Arranging the items selected (placed on their own), one undo step each: aligned on the item the panels show (the one
/// clicked last), sized like it, spaced evenly, brought to the front of their container or sent to its back.
/// </summary>
public sealed partial class DesignViewModel
{
    /// <summary>How many items an arrangement needs: two to align or size alike, three to space, one to order.</summary>
    public static int Needs(Arrangement how) => how switch
    {
        Arrangement.SpaceAcross or Arrangement.SpaceDown => 3,
        Arrangement.BringToFront or Arrangement.SendToBack => 1,
        _ => 2,
    };

    public static string Describe(Arrangement how) => how switch
    {
        Arrangement.AlignLefts => "Align lefts",
        Arrangement.AlignCenters => "Align centers",
        Arrangement.AlignRights => "Align rights",
        Arrangement.AlignTops => "Align tops",
        Arrangement.AlignMiddles => "Align middles",
        Arrangement.AlignBottoms => "Align bottoms",
        Arrangement.SameWidth => "Same width",
        Arrangement.SameHeight => "Same height",
        Arrangement.SameSize => "Same size",
        Arrangement.SpaceAcross => "Space evenly across",
        Arrangement.SpaceDown => "Space evenly down",
        Arrangement.BringToFront => "Bring to front",
        _ => "Send to back",
    };

    /// <summary>Arranges the items selected; returns why it was refused (too few, one fills a tablix cell), or null.</summary>
    public string? Arrange(Arrangement how)
    {
        if (Document is null || Layout is not { } layout || _selection.Count == 0) return Refuse("Select items on the design first.");
        var boxes = new List<LayoutBox>();
        foreach (RdlReportItem item in _selection)
        {
            if (layout.Find(item) is not { } box) return Refuse("Select items on the design first.");
            if (box.InCell) return Refuse($"{item.Name} fills its tablix cell: it is not arranged.");
            boxes.Add(box);
        }
        if (boxes.Count < Needs(how)) return Refuse($"{Describe(how)}: select {Needs(how)} items or more.");

        string what = boxes.Count == 1 ? boxes[0].Item.Name : $"{boxes.Count} items";
        if (how is Arrangement.BringToFront or Arrangement.SendToBack)
        {
            List<RdlChange> order = Reorder(boxes.Select(b => b.Item.Element).ToList(), how == Arrangement.BringToFront);
            if (order.Count == 0)
            {
                Status = $"{Describe(how)}: {what} already there.";
                return null;
            }
            Do(new DesignEdit($"{Describe(how)}: {what}", order));
            return null;
        }

        LayoutRect key = boxes[^1].Rect.Normalized;            // the item clicked last
        var changes = new List<RdlChange>();
        if (how is Arrangement.SpaceAcross or Arrangement.SpaceDown)
        {
            bool across = how == Arrangement.SpaceAcross;
            List<(LayoutBox Box, LayoutRect Rect)> sorted = boxes.Select(b => (b, b.Rect.Normalized)).OrderBy(p => across ? p.Normalized.X : p.Normalized.Y).ToList();
            double start = across ? sorted[0].Rect.X : sorted[0].Rect.Y;
            double end = sorted.Max(p => across ? p.Rect.Right : p.Rect.Bottom);
            double gap = (end - start - sorted.Sum(p => across ? p.Rect.Width : p.Rect.Height)) / (sorted.Count - 1);
            double at = start;
            foreach ((LayoutBox box, LayoutRect rect) in sorted)
            {
                double delta = at - (across ? rect.X : rect.Y);
                changes.AddRange(PlaceChanges(box, across ? delta : 0, across ? 0 : delta, 0, 0, snap: false));
                at += (across ? rect.Width : rect.Height) + gap;
            }
        }
        else
        {
            foreach (LayoutBox box in boxes.Take(boxes.Count - 1))
            {
                LayoutRect r = box.Rect.Normalized;
                (double left, double top, double width, double height) = how switch
                {
                    Arrangement.AlignLefts => (key.X - r.X, 0.0, 0.0, 0.0),
                    Arrangement.AlignCenters => (key.X + key.Width / 2 - (r.X + r.Width / 2), 0, 0, 0),
                    Arrangement.AlignRights => (key.Right - r.Right, 0, 0, 0),
                    Arrangement.AlignTops => (0, key.Y - r.Y, 0, 0),
                    Arrangement.AlignMiddles => (0, key.Y + key.Height / 2 - (r.Y + r.Height / 2), 0, 0),
                    Arrangement.AlignBottoms => (0, key.Bottom - r.Bottom, 0, 0),
                    Arrangement.SameWidth => (0, 0, key.Width - r.Width, 0),
                    Arrangement.SameHeight => (0, 0, 0, key.Height - r.Height),
                    _ => (0, 0, key.Width - r.Width, key.Height - r.Height),
                };
                changes.AddRange(PlaceChanges(box, left, top, width, height, snap: false));
            }
        }
        if (changes.Count == 0)
        {
            Status = $"{Describe(how)}: nothing to change.";
            return null;
        }
        DoPlaced(Elements(boxes), $"{Describe(how)}: {what}", changes);
        return null;
    }

    // The ZIndex of the items moved to the front (back) of their siblings, the others keeping their order: each container's
    // items numbered again from 0 (ZIndex left out for 0, as Visual Studio writes it), only those whose value changes set.
    private static List<RdlChange> Reorder(IReadOnlyList<XmlElement> moved, bool front)
    {
        var changes = new List<RdlChange>();
        foreach (IGrouping<XmlNode, XmlElement> container in moved.GroupBy(e => e.ParentNode!))
        {
            List<XmlElement> siblings = container.Key.ChildNodes.OfType<XmlElement>().ToList();
            List<XmlElement> order = siblings.OrderBy(ZIndexOf).ToList();          // stable: ties keep the document's order
            var movedHere = container.ToHashSet();
            List<XmlElement> rest = order.Where(e => !movedHere.Contains(e)).ToList(), chosen = order.Where(movedHere.Contains).ToList();
            List<XmlElement> wanted = front ? [.. rest, .. chosen] : [.. chosen, .. rest];
            if (wanted.SequenceEqual(order) && wanted.Select(ZIndexOf).SequenceEqual(Enumerable.Range(0, wanted.Count))) continue;
            for (int i = 0; i < wanted.Count; i++)
            {
                if (ZIndexOf(wanted[i]) == i && (i != 0 || RdlItems.Child(wanted[i], "ZIndex") is null)) continue;
                if (RdlChange.SetProperty(wanted[i], "ZIndex", i == 0 ? null : i.ToString(CultureInfo.InvariantCulture)) is { } change) changes.Add(change);
            }
        }
        return changes;
    }

    // An item's ZIndex written (0: none, the default).
    private static void SetZIndex(XmlElement item, int z)
    {
        XmlElement? zIndex = RdlItems.Child(item, "ZIndex");
        if (z == 0) { if (zIndex is not null) item.RemoveChild(zIndex); return; }
        zIndex ??= (XmlElement)item.AppendChild(item.OwnerDocument.CreateElement("ZIndex", item.NamespaceURI))!;
        zIndex.InnerText = z.ToString(CultureInfo.InvariantCulture);
    }

    private static int ZIndexOf(XmlElement item) =>
        int.TryParse(RdlItems.Child(item, "ZIndex")?.InnerText, NumberStyles.Integer, CultureInfo.InvariantCulture, out int z) ? z : 0;
}
