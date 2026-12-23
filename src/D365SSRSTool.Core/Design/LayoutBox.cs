using D365KnowledgeBase.Reports;

namespace D365SSRSTool.Core.Design;

/// <summary>
/// Where a report item is drawn. <see cref="InCell"/>: the item fills a tablix cell (body, header or corner), so its
/// rectangle is the cell's, whatever the item says.
/// </summary>
public sealed record LayoutBox(RdlReportItem Item, LayoutRect Rect, int Depth, bool InCell)
{
    public bool IsLine => Item.Kind == "Line";

    /// <summary>True when the point is on the item: inside its rectangle, or for a line within <paramref name="tolerance"/> inches of it.</summary>
    public bool HitTest(double x, double y, double tolerance)
    {
        if (!IsLine) return Rect.Contains(x, y);

        double dx = Rect.Width, dy = Rect.Height;
        double lengthSquared = dx * dx + dy * dy;
        double t = lengthSquared == 0 ? 0 : Math.Clamp(((x - Rect.X) * dx + (y - Rect.Y) * dy) / lengthSquared, 0, 1);
        double px = Rect.X + t * dx - x, py = Rect.Y + t * dy - y;
        return px * px + py * py <= tolerance * tolerance;
    }
}
