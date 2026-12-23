namespace D365SSRSTool.Core.Design;

/// <summary>The edges a drag on the design moves: all of them to move the items, some to size them.</summary>
[Flags]
public enum DragEdges { None = 0, Left = 1, Top = 2, Right = 4, Bottom = 8, All = Left | Top | Right | Bottom }

/// <summary>A snapline the design draws while dragging: vertical at X = <see cref="At"/> (else horizontal at Y), from and to, inches.</summary>
public sealed record GuideLine(bool Vertical, double At, double From, double To);

/// <summary>
/// The deltas a drag ends with, inches (as <c>DesignViewModel.Place</c> takes them), and the snaplines that set them.
/// </summary>
public sealed record GuidedDrag(double Left, double Top, double Width, double Height, IReadOnlyList<GuideLine> Lines)
{
    public bool IsEmpty => Left == 0 && Top == 0 && Width == 0 && Height == 0;
}

/// <summary>
/// Snaplines, as Visual Studio's report designer draws them: while items are moved or sized, an edge (or a centre,
/// when they move) within reach of an edge or centre of another item in the same container, or of the container's
/// own edges, lands on it. An axis no line takes lands the key edge on the grid. Free (Ctrl): the pointer's deltas,
/// neither lines nor grid.
/// </summary>
public static class SnapGuides
{
    /// <summary>
    /// The deltas for <paramref name="moving"/> dragged by (<paramref name="dx"/>, <paramref name="dy"/>) inches on
    /// <paramref name="edges"/>; <paramref name="reach"/>: how near (inches) a line takes an edge; <paramref name="grid"/>:
    /// the grid step (inches) of an axis no line takes. Every item gets the same deltas.
    /// </summary>
    public static GuidedDrag Find(DesignLayout layout, IReadOnlyList<LayoutBox> moving, DragEdges edges, double dx, double dy,
                                  double reach, double grid, bool free)
    {
        if (moving.Count == 0) return new GuidedDrag(0, 0, 0, 0, []);
        bool move = edges == DragEdges.All;
        if (free) return Deltas(edges, dx, dy, []);

        // The positions an edge can land on, per moving box: its siblings' edges and centres, its container's edges.
        var xs = new List<(double At, LayoutRect Of)>();
        var ys = new List<(double At, LayoutRect Of)>();
        var moved = new HashSet<System.Xml.XmlElement>(moving.Select(b => b.Item.Element));
        foreach (LayoutBox box in moving)
        {
            foreach (LayoutBox other in layout.Boxes)
            {
                if (moved.Contains(other.Item.Element) || !SameContainer(other, box)) continue;
                LayoutRect r = other.Rect.Normalized;
                xs.AddRange([(r.X, r), (r.X + r.Width / 2, r), (r.Right, r)]);
                ys.AddRange([(r.Y, r), (r.Y + r.Height / 2, r), (r.Bottom, r)]);
            }
            if (Container(layout, box) is { } c)
            {
                xs.AddRange([(c.X, c), (c.Right, c)]);
                ys.AddRange([(c.Y, c), (c.Bottom, c)]);
            }
        }

        // The edges that move, where the pointer takes them: X (Left, centre, Right) and Y alike.
        IEnumerable<double> Moved(Func<LayoutRect, (double Low, double Mid, double High)> sides, bool low, bool high, double d) =>
            moving.SelectMany(b =>
            {
                (double l, double m, double h) = sides(b.Rect.Normalized);
                return move ? new[] { l + d, m + d, h + d } : low ? [l + d] : high ? [h + d] : [];
            });
        var lines = new List<GuideLine>();
        double? snapX = Nearest(Moved(r => (r.X, r.X + r.Width / 2, r.Right), edges.HasFlag(DragEdges.Left), edges.HasFlag(DragEdges.Right), dx), xs, reach) + dx;   // the pointer's delta, corrected onto the line
        double? snapY = Nearest(Moved(r => (r.Y, r.Y + r.Height / 2, r.Bottom), edges.HasFlag(DragEdges.Top), edges.HasFlag(DragEdges.Bottom), dy), ys, reach) + dy;

        // The key edge (the first box's left or right, top or bottom) on the grid where no line takes the axis.
        LayoutRect key = moving[0].Rect.Normalized;
        double OnGrid(double edge, double d) => d == 0 ? 0 : Math.Round((edge + d) / grid) * grid - edge;
        double gx = snapX ?? OnGrid(edges.HasFlag(DragEdges.Left) || move ? key.X : key.Right, dx);
        double gy = snapY ?? OnGrid(edges.HasFlag(DragEdges.Top) || move ? key.Y : key.Bottom, dy);

        // The lines drawn: each position an edge now sits on, from the item that set it to the items moved.
        if (snapX is not null)
            foreach (double at in Moved(r => (r.X, r.X + r.Width / 2, r.Right), edges.HasFlag(DragEdges.Left), edges.HasFlag(DragEdges.Right), gx).Distinct())
                foreach (var (x, of) in xs.Where(c => Math.Abs(c.At - at) < 1e-6))
                    lines.Add(Line(true, x, of, moving, edges, gx, gy));
        if (snapY is not null)
            foreach (double at in Moved(r => (r.Y, r.Y + r.Height / 2, r.Bottom), edges.HasFlag(DragEdges.Top), edges.HasFlag(DragEdges.Bottom), gy).Distinct())
                foreach (var (y, of) in ys.Where(c => Math.Abs(c.At - at) < 1e-6))
                    lines.Add(Line(false, y, of, moving, edges, gx, gy));
        return Deltas(edges, gx, gy, lines.Distinct().ToList());
    }

    // The delta that brings the nearest moving edge onto a line within reach; null when none is.
    private static double? Nearest(IEnumerable<double> edges, List<(double At, LayoutRect Of)> lines, double reach)
    {
        double? best = null;
        foreach (double edge in edges)
            foreach (var (at, _) in lines)
                if (Math.Abs(at - edge) <= reach && (best is null || Math.Abs(at - edge) < Math.Abs(best.Value)))
                    best = at - edge;
        return best;
    }

    // Edge deltas as Place takes them: a left or top edge moves the origin and shrinks the size by as much.
    private static GuidedDrag Deltas(DragEdges edges, double dx, double dy, IReadOnlyList<GuideLine> lines)
    {
        if (edges == DragEdges.All) return new GuidedDrag(dx, dy, 0, 0, lines);
        double left = edges.HasFlag(DragEdges.Left) ? dx : 0, top = edges.HasFlag(DragEdges.Top) ? dy : 0;
        double width = edges.HasFlag(DragEdges.Left) ? -dx : edges.HasFlag(DragEdges.Right) ? dx : 0;
        double height = edges.HasFlag(DragEdges.Top) ? -dy : edges.HasFlag(DragEdges.Bottom) ? dy : 0;
        return new GuidedDrag(left, top, width, height, lines);
    }

    // A snapline across the item it aligns with and the items moved (where they will be).
    private static GuideLine Line(bool vertical, double at, LayoutRect of, IReadOnlyList<LayoutBox> moving, DragEdges edges, double dx, double dy)
    {
        GuidedDrag d = Deltas(edges, dx, dy, []);
        double from = vertical ? of.Y : of.X, to = vertical ? of.Bottom : of.Right;
        foreach (LayoutBox box in moving)
        {
            LayoutRect r = box.Rect.Normalized;
            double low = vertical ? r.Y + d.Top : r.X + d.Left, high = low + (vertical ? r.Height + d.Height : r.Width + d.Width);
            (from, to) = (Math.Min(from, low), Math.Max(to, high));
        }
        return new GuideLine(vertical, at, from, to);
    }

    private static bool SameContainer(LayoutBox a, LayoutBox b) =>
        a.Item.Parent?.Element == b.Item.Parent?.Element && a.Item.Area == b.Item.Area && !a.InCell && !b.InCell;

    // The rectangle an item sits in, or its band.
    private static LayoutRect? Container(DesignLayout layout, LayoutBox box) =>
        box.Item.Parent is { } parent ? layout.Find(parent)?.Rect.Normalized
            : layout.Bands.FirstOrDefault(b => b.Area == box.Item.Area)?.Rect;
}
