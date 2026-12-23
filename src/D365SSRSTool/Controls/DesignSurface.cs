using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml;
using D365KnowledgeBase.Reports;
using D365SSRSTool.Core.Design;
using D365SSRSTool.Core.ViewModels;
using Edges = D365SSRSTool.Core.Design.DragEdges;

namespace D365SSRSTool.Controls;

/// <summary>
/// Draws a design as Visual Studio's report designer shows it: the page header, body and footer, each item at its
/// RDL position with its background, borders and text, tablixes as their cell grid. Click selects an item (alone, also
/// when several are selected), a tablix's bar its row or column, a double-click on it the row's cells; Ctrl+click
/// and a band drawn on empty space select several; items placed on their own move by dragging and the arrows, size by
/// the handles (each item selected shows its own; any of them sizes them all) and Shift+arrows, one undo step each; a
/// drag lands on snaplines or the 1/32 in grid, Ctrl held: free (<see cref="SnapGuides"/>); Ctrl+wheel zooms. What is drawn comes from
/// <see cref="DesignViewModel.Layout"/>; edits go through <see cref="DesignViewModel.Place(RdlReportItem, double, double, double, double)"/>.
/// </summary>
public sealed class DesignSurface : FrameworkElement
{
    public static readonly DependencyProperty DesignProperty = DependencyProperty.Register(
        nameof(Design), typeof(DesignViewModel), typeof(DesignSurface), new PropertyMetadata(null, OnDesignChanged));

    private const double Gutter = 30;                       // left of the page: the band titles
    private const double PageMargin = 20;
    private const double HandleSize = 10;                   // the group handles beside a selected tablix

    private static readonly Brush PageBrush = Frozen(new SolidColorBrush(Colors.White));
    private static readonly Pen BandPen = Frozen(new Pen(Frozen(new SolidColorBrush(Color.FromRgb(0x9A, 0x9A, 0x9A))), 1) { DashStyle = DashStyles.Dash });
    private static readonly Pen OutlinePen = Frozen(new Pen(Frozen(new SolidColorBrush(Color.FromArgb(0x40, 0, 0, 0))), 0.5) { DashStyle = DashStyles.Dot });
    private static readonly Pen GridPen = Frozen(new Pen(Frozen(new SolidColorBrush(Color.FromArgb(0x50, 0, 0, 0))), 0.5));
    private static readonly Brush BlockBrush = Frozen(new SolidColorBrush(Color.FromRgb(0xEE, 0xEE, 0xEE)));
    private static readonly Pen BlockPen = Frozen(new Pen(Frozen(new SolidColorBrush(Color.FromRgb(0x99, 0x99, 0x99))), 1));
    private static readonly Brush HighlightFill = Frozen(new SolidColorBrush(Color.FromArgb(0x50, 0x3C, 0xC8, 0x64)));
    private static readonly Pen HighlightPen = Frozen(new Pen(Frozen(new SolidColorBrush(Color.FromRgb(0x22, 0xA0, 0x4A))), 2));
    private static readonly Brush HandleBrush = Frozen(new SolidColorBrush(Color.FromRgb(0xD6, 0xD6, 0xD6)));
    private static readonly Brush HandleLabelBrush = Frozen(new SolidColorBrush(Color.FromArgb(0xE6, 0xFF, 0xFF, 0xF0)));
    private static readonly Brush DarkText = Frozen(new SolidColorBrush(Color.FromRgb(0x33, 0x33, 0x33)));
    private static readonly Typeface UiFace = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

    private readonly Dictionary<XmlElement, ImageSource?> _images = [];

    static DesignSurface()
    {
        FocusableProperty.OverrideMetadata(typeof(DesignSurface), new FrameworkPropertyMetadata(true));
        AllowDropProperty.OverrideMetadata(typeof(DesignSurface), new FrameworkPropertyMetadata(true));
    }

    public DesignViewModel? Design
    {
        get => (DesignViewModel?)GetValue(DesignProperty);
        set => SetValue(DesignProperty, value);
    }

    private DesignLayout? Layout => Design?.Layout;

    private double Scale => 96 * (Design?.Zoom ?? 1);

    private double PixelsPerDip => VisualTreeHelper.GetDpi(this).PixelsPerDip;

    protected override Size MeasureOverride(Size availableSize)
    {
        if (Layout is not { } layout) return new Size(0, 0);
        // The page width line is always drawn, past the body when the page is wider: room for it and its label.
        double width = Math.Max(layout.ExtentWidth * Scale, layout.Fit.Printable * Scale + PageWidthLabel(layout.Fit).Width);
        return new Size(Gutter + width + 2 * PageMargin, layout.ExtentHeight * Scale + 2 * PageMargin);
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));   // so that clicks land anywhere
        if (Layout is not { } layout || Design is not { } design) return;

        dc.PushTransform(new TranslateTransform(Gutter + PageMargin, PageMargin));
        DrawBands(dc, layout);

        TablixLayout[] tablixes = layout.Tablixes.ToArray();
        foreach (LayoutBox box in layout.Boxes)
        {
            DrawItem(dc, design, box);
            if (box.Item.Kind == "Tablix" && tablixes.FirstOrDefault(t => t.Tablix.Element == box.Item.Element) is { } tablix)
                foreach (LayoutRect cell in tablix.Cells) dc.DrawRectangle(null, GridPen, ToRect(cell));
        }

        foreach (LayoutBox box in layout.Boxes.Where(b => design.Highlighted.Contains(b.Item.Element)))
            dc.DrawRectangle(HighlightFill, HighlightPen, Inflate(ToRect(box.Rect.Normalized), 1));

        var accent = (Brush)(TryFindResource("AccentBrush") ?? Brushes.DodgerBlue);
        DrawParts(dc, design, layout, accent);
        if (design.ActiveTablix is { } around) DrawHandles(dc, design, around, accent);
        foreach (RdlReportItem item in design.SelectedItems)
        {
            // The item the panels show: a thicker outline than the others selected with it; a cell's thicker still.
            if (layout.Find(item) is { } box)
                dc.DrawRectangle(null, new Pen(accent, (item.Element == design.SelectedItem?.Element ? 2 : 1.25) + (box.InCell ? 1 : 0)),
                                 Inflate(ToRect(box.Rect.Normalized), box.InCell ? 0.5 : 1.5));
        }
        DrawEditing(dc, accent);
        DrawEdge(dc, accent);
        if (_dropTarget is { } drop) DrawDrop(dc, drop);
        dc.Pop();
    }

    // ================= Moving and resizing, several items selected =================

    private const double GripSize = 7;                      // the resize handles, in screen pixels
    private const double DragThreshold = 3;                 // pixels before a press becomes a drag
    private const double SnapReach = 4;                     // pixels within which a snapline takes an edge

    private static readonly Brush BandFill = Frozen(new SolidColorBrush(Color.FromArgb(0x26, 0x33, 0x99, 0xFF)));
    private static readonly Pen GuidePen = Frozen(new Pen(Frozen(new SolidColorBrush(Color.FromRgb(0xD0, 0x40, 0xD0))), 1));
    private static readonly Pen BracketPen = Frozen(new Pen(Frozen(new SolidColorBrush(Color.FromRgb(0x55, 0x55, 0x55))), 1));

    // A tablix row's bottom (a column's right) being dragged on its bar: its height (width).
    private sealed record BandSizing(TablixLayout Tablix, TablixAxis Axis, int Index, Point Start)
    {
        public Vector Delta { get; set; }
        public bool Started { get; set; }
    }

    private BandSizing? _bandSizing;
    private (TablixAxis Axis, int Index)? _barAnchor;      // the bar clicked last: Shift+click selects up to another
    private RdlReportItem? _cellAnchor;                     // the cell clicked last: Shift+click selects the cells between

    // What the bars of the active tablix hold under the pointer: the corner (Axis null), a bar, a bar's far edge, or a
    // group (its bracket in the bar; the label beside the bar: the innermost group of that row or column).
    private readonly record struct BarHit(TablixLayout Tablix, TablixAxis? Axis, int Index, bool Edge = false, string? Group = null);

    private BarHit? BarAt(Point p)
    {
        if (Design?.ActiveTablix is not { } tablix) return null;
        var local = new Point(p.X - Gutter - PageMargin, p.Y - PageMargin);
        if (Inflate(Corner(tablix), 1).Contains(local)) return new BarHit(tablix, null, -1);
        foreach (TablixAxis axis in new[] { TablixAxis.Row, TablixAxis.Column })
        {
            bool row = axis == TablixAxis.Row;
            IReadOnlyList<TablixBand> bands = row ? tablix.Rows : tablix.Columns;
            for (int i = 0; i < bands.Count; i++)
            {
                Rect bar = row ? RowBar(tablix, i) : ColumnBar(tablix, i);
                if (row ? local.X >= bar.Left && local.X <= bar.Right : local.Y >= bar.Top && local.Y <= bar.Bottom)
                {
                    if (Math.Abs(row ? local.Y - bar.Bottom : local.X - bar.Right) <= EdgeReach) return new BarHit(tablix, axis, i, Edge: true);
                    if (bar.Contains(local)) return new BarHit(tablix, axis, i, Group: BracketAt(bands[i], row ? local.X - bar.Left : local.Y - bar.Top));
                }
                else if (Label(tablix, axis, i) is { } label && label.Box.Contains(local))
                    return new BarHit(tablix, axis, i, Group: bands[i].Path.LastOrDefault());
            }
        }
        return null;
    }

    // The group whose bracket is at that distance across a bar, null between or past them.
    private static string? BracketAt(TablixBand band, double across)
    {
        for (int depth = 0; depth < Math.Min(BracketDepth, band.Path.Count - (band.Details ? 1 : 0)); depth++)
            if (Math.Abs(across - BracketPlace(depth)) <= BracketStep / 2) return band.Path[depth];
        return null;
    }

    // A press on the bars: the corner selects the tablix (and drags it), a bar's edge sizes its row or column, a bracket
    // or a label selects its group, a bar its row or column (Ctrl: in or out; Shift: up to the bar clicked before). The
    // second press of a double-click selects the items of its cells instead.
    private void PressBar(BarHit bar, DesignViewModel design, Point p, bool ctrl, bool shift, bool twice)
    {
        RdlReportItem tablix = bar.Tablix.Tablix;
        if (bar.Axis is not { } axis)
        {
            design.SelectedItem = tablix;
            if (Layout?.Find(tablix) is { InCell: false } box) _drag = new Drag(box, Edges.All, p);
            return;
        }
        if (bar.Edge)
        {
            _bandSizing = new BandSizing(bar.Tablix, axis, bar.Index, p);
            return;
        }
        if (bar.Group is { } group && !ctrl && !shift)
        {
            design.SelectGroup(group);
            return;
        }
        if (twice)
        {
            design.SelectTablixBands(tablix, axis, bar.Index, bar.Index, add: ctrl);
            return;
        }
        int from = shift && _barAnchor is { } anchor && anchor.Axis == axis ? anchor.Index : bar.Index;
        design.SelectLines(tablix, axis, from, bar.Index, toggle: ctrl);
        if (!shift) _barAnchor = (axis, bar.Index);
    }

    // Where the rows (columns) first..last of a tablix are drawn, from side to side; null when it no longer has them.
    private Rect? Span(TablixLayout tablix, TablixAxis axis, int first, int last)
    {
        bool row = axis == TablixAxis.Row;
        if (first < 0 || last >= (row ? tablix.Rows : tablix.Columns).Count) return null;
        Rect r = ToRect(tablix.Rect), a = row ? RowBar(tablix, first) : ColumnBar(tablix, first), b = row ? RowBar(tablix, last) : ColumnBar(tablix, last);
        return row ? new Rect(r.X, a.Top, r.Width, b.Bottom - a.Top) : new Rect(a.Left, r.Y, b.Right - a.Left, r.Height);
    }

    // The drag under way: the item pressed (the key: its edges go on the snaplines or the grid), which edges move (All:
    // the selection moves; else every item selected is sized by as much), where it started, how far it went.
    private sealed record Drag(LayoutBox Box, Edges Edges, Point Start)
    {
        public Vector Delta { get; set; }
        public bool Started { get; set; }
    }

    // The rubber band under way: where it started and where the pointer is (control pixels); Add: Ctrl, its items join the selection.
    private sealed record Band(Point Start, bool Add)
    {
        public Point End { get; set; }
        public bool OnNothing { get; init; }           // pressed on no item: a click selects the band or the page there
        public bool Started { get; set; }
    }

    private Drag? _drag;
    private Band? _band;

    /// <summary>
    /// Scrolls what is selected into view, its bars too: the item clicked last, the group's rows (columns), those selected
    /// themselves or the page part; from its top left corner when it is larger than the view, not at all when it is all in view.
    /// </summary>
    public void ShowSelection()
    {
        if (Design is not { } design || Layout is not { } layout) return;
        Rect? place = null;
        if (design.SelectedItem is { } item) place = layout.Find(item) is { } box ? ToRect(box.Rect.Normalized) : null;
        else if (design.SelectedGroup is { } group && design.ActiveTablix is { } tablix)
        {
            (int first, int last) = DesignViewModel.GroupLines(group);
            place = Span(tablix, group.Axis, first, last);
        }
        else if (design.SelectedLines is { Indexes: [.., var line] } lines && design.ActiveTablix is { } around) place = Span(around, lines.Axis, line, line);
        else if (design.SelectedPart is { } part && layout.Bands.FirstOrDefault(b => DesignViewModel.PartOf(b.Area) == part) is { } band) place = ToRect(band.Rect);
        if (place is not { } rect) return;

        // Its place on the surface, with room on its left for the group labels, above it for the bars.
        rect = new Rect(rect.X, rect.Y + PageMargin - HandleSize - 6, rect.Width + Gutter + PageMargin + 6, rect.Height + HandleSize + 12);
        for (DependencyObject? at = VisualTreeHelper.GetParent(this); at is not null; at = VisualTreeHelper.GetParent(at))
        {
            if (at is not ScrollViewer view) continue;
            rect.Width = Math.Min(rect.Width, Math.Max(1, view.ViewportWidth));
            rect.Height = Math.Min(rect.Height, Math.Max(1, view.ViewportHeight));
            break;
        }
        BringIntoView(rect);
    }

    /// <summary>Where the design's menu was last opened, in inches on the design: Paste puts the items there.</summary>
    public Point? ContextPoint { get; private set; }

    private Point ToInches(Point p) => new((p.X - Gutter - PageMargin) / Scale, (p.Y - PageMargin) / Scale);

    // Where the items selected are drawn when all of them can move (none fills a tablix cell); empty otherwise.
    private IReadOnlyList<LayoutBox> MovableSet()
    {
        if (Design is not { } design || Layout is not { } layout) return [];
        var boxes = new List<LayoutBox>();
        foreach (RdlReportItem item in design.SelectedItems)
        {
            if (layout.Find(item) is not { InCell: false } box) return [];
            boxes.Add(box);
        }
        return boxes;
    }

    private bool IsOn(LayoutBox box, Point at) => box.IsLine ? box.HitTest(at.X, at.Y, 4 / Scale) : box.Rect.Normalized.Contains(at.X, at.Y);

    private static bool IsSelected(DesignViewModel design, RdlReportItem item) => design.SelectedItems.Any(i => i.Element == item.Element);

    // The handles of a box (lines: none), in surface coordinates before the page offset.
    private IEnumerable<(Edges Edges, Rect Rect)> Grips(LayoutBox box)
    {
        if (box.IsLine) yield break;
        Rect r = ToRect(box.Rect.Normalized);
        double h = GripSize / 2;
        foreach (var (edges, x, y) in new[]
                 {
                     (Edges.Left | Edges.Top, r.Left, r.Top), (Edges.Top, r.Left + r.Width / 2, r.Top), (Edges.Right | Edges.Top, r.Right, r.Top),
                     (Edges.Left, r.Left, r.Top + r.Height / 2), (Edges.Right, r.Right, r.Top + r.Height / 2),
                     (Edges.Left | Edges.Bottom, r.Left, r.Bottom), (Edges.Bottom, r.Left + r.Width / 2, r.Bottom), (Edges.Right | Edges.Bottom, r.Right, r.Bottom),
                 })
            yield return (edges, new Rect(x - h, y - h, GripSize, GripSize));
    }

    private Edges GripAt(LayoutBox box, Point p)
    {
        var local = new Point(p.X - Gutter - PageMargin, p.Y - PageMargin);
        foreach (var (edges, rect) in Grips(box))
            if (Inflate(rect, 2).Contains(local)) return edges;
        return Edges.None;
    }

    // The handle under the pointer among those of every item selected (each one shows its own).
    private (LayoutBox Box, Edges Edges)? GripUnder(Point p)
    {
        foreach (LayoutBox box in MovableSet())
            if (GripAt(box, p) is var edges and not Edges.None) return (box, edges);
        return null;
    }

    // Where a drag takes the items: the key first, then the others selected (a resize leaves lines out); snaplines and
    // the grid, or free while Ctrl is held.
    private (IReadOnlyList<LayoutBox> Boxes, GuidedDrag Deltas)? Guided(Drag drag)
    {
        if (Layout is not { } layout) return null;
        List<LayoutBox> boxes = [drag.Box, .. MovableSet().Where(b => b.Item.Element != drag.Box.Item.Element && (drag.Edges == Edges.All || !b.IsLine))];
        bool free = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        return (boxes, SnapGuides.Find(layout, boxes, drag.Edges, drag.Delta.X / Scale, drag.Delta.Y / Scale, SnapReach / Scale, DesignViewModel.Snap, free));
    }

    /// <summary>A right click selects the item under the pointer first (one of the items selected keeps them): the design's menu acts on it.</summary>
    protected override void OnMouseRightButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseRightButtonDown(e);
        Focus();
        if (Layout is not { } layout || Design is not { } design) return;
        Point at = ToInches(e.GetPosition(this));
        ContextPoint = at;
        if (BarAt(e.GetPosition(this)) is { } bar)
        {
            // The menu is the tablix's, the group's, or the row's or column's (one of those selected keeps them).
            RdlReportItem tablix = bar.Tablix.Tablix;
            if (bar.Axis is not { } axis) design.SelectedItem = tablix;
            else if (bar.Group is { } group) design.SelectGroup(group);
            else if (design.SelectedLines?.Holds(tablix, axis, bar.Index) != true) design.SelectLines(tablix, axis, bar.Index, bar.Index);
            return;
        }
        LayoutBox? hit = layout.HitTest(at.X, at.Y, 4 / Scale);
        if (hit is null)
        {
            design.ClearSelection();
            design.SelectedPart = design.PartAt(at.X, at.Y);      // the menu offers the page header and footer
        }
        else if (!IsSelected(design, hit.Item)) design.SelectedItem = hit.Item;
    }

    /// <summary>
    /// A press selects the item under the pointer, and a drag moves it; on an item of the selection, a drag moves them
    /// all, and a click without one selects that item alone. On empty space or a tablix cell, a drag draws a band selecting
    /// the items wholly inside it. Ctrl+click puts an item in or out of the selection; Ctrl+drag adds a band's items.
    /// </summary>
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        Focus();
        if (Layout is null || Design is null) return;
        Press(e.GetPosition(this), Keyboard.Modifiers, e.ClickCount);
        if (_drag is not null || _band is not null || _edge is not null || _bandSizing is not null) CaptureMouse();
        e.Handled = true;
    }

    /// <summary>What a press of the left button does at a point of the control; <paramref name="clicks"/> 2: the second one of a double-click.</summary>
    internal void Press(Point p, ModifierKeys keys, int clicks)
    {
        if (Layout is not { } layout || Design is not { } design) return;
        Point at = ToInches(p);
        bool ctrl = keys.HasFlag(ModifierKeys.Control), shift = keys.HasFlag(ModifierKeys.Shift);
        LayoutBox? hit = layout.HitTest(at.X, at.Y, 4 / Scale);
        if (!ctrl && GripUnder(p) is { } grip)
        {
            _drag = new Drag(grip.Box, grip.Edges, p);
        }
        else if (BarAt(p) is { } bar)
        {
            PressBar(bar, design, p, ctrl, shift, twice: clicks == 2);
        }
        else if (!ctrl && shift && hit is not null && _cellAnchor is { } anchor
                 && design.SelectCellRange(anchor, hit.Item))
        {
            // Shift+click in a tablix: the cells between the one clicked before and this one.
        }
        else if (!ctrl && EdgeAt(p) is { } edge)
        {
            _edge = new EdgeDrag(edge.Part, edge.Width, p);
        }
        else if (ctrl)
        {
            if (hit is not null) design.Select(hit.Item, ItemSelection.Toggle);
            else _band = new Band(p, Add: true) { End = p };
        }
        else
        {
            if (hit is null)
            {
                design.SelectedItem = null;
                design.SelectedGroup = null;
                design.SelectedLines = null;
            }
            else if (!IsSelected(design, hit.Item)) design.SelectedItem = hit.Item;
            _cellAnchor = hit is not null && layout.TablixAround(hit.Item) is not null ? hit.Item : null;
            if (hit is not null && MovableSet().FirstOrDefault(b => b.Item.Element == hit.Item.Element) is { } pressed)
                _drag = new Drag(pressed, Edges.All, p);           // may move all of them: alone when released without a drag
            else
            {
                if (hit is not null && design.SelectedItems.Count > 1) design.Select(hit.Item);      // a cell among those selected
                _band = new Band(p, Add: false) { End = p, OnNothing = hit is null };
            }
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        Point p = e.GetPosition(this);
        if (_drag is { } drag && IsMouseCaptured)
        {
            drag.Delta = p - drag.Start;
            drag.Started |= Math.Abs(drag.Delta.X) >= DragThreshold || Math.Abs(drag.Delta.Y) >= DragThreshold;
            if (drag.Started) InvalidateVisual();
            return;
        }
        if (_bandSizing is { } sizing && IsMouseCaptured)
        {
            sizing.Delta = p - sizing.Start;
            sizing.Started |= Math.Abs(sizing.Delta.X) >= DragThreshold || Math.Abs(sizing.Delta.Y) >= DragThreshold;
            if (sizing.Started) InvalidateVisual();
            return;
        }
        if (_edge is { } edge && IsMouseCaptured)
        {
            edge.Delta = p - edge.Start;
            edge.Started |= Math.Abs(edge.Delta.X) >= DragThreshold || Math.Abs(edge.Delta.Y) >= DragThreshold;
            if (edge.Started) InvalidateVisual();
            return;
        }
        if (_band is { } band && IsMouseCaptured)
        {
            band.End = p;
            band.Started |= Math.Abs(p.X - band.Start.X) >= DragThreshold || Math.Abs(p.Y - band.Start.Y) >= DragThreshold;
            if (band.Started) InvalidateVisual();
            return;
        }

        // The cursor says what a press would do.
        Point at = ToInches(p);
        Cursor = GripUnder(p)?.Edges is { } grip
            ? grip switch
            {
                Edges.Left or Edges.Right => Cursors.SizeWE,
                Edges.Top or Edges.Bottom => Cursors.SizeNS,
                Edges.Left | Edges.Top or Edges.Right | Edges.Bottom => Cursors.SizeNWSE,
                _ => Cursors.SizeNESW,
            }
            : BarAt(p) is { } barUnder ? (barUnder.Axis is null ? Cursors.SizeAll : !barUnder.Edge ? Cursors.Hand : barUnder.Axis == TablixAxis.Row ? Cursors.SizeNS : Cursors.SizeWE)
            : EdgeAt(p) is { } edgeUnder ? (edgeUnder.Width ? Cursors.SizeWE : Cursors.SizeNS)
            : MovableSet().Any(b => IsOn(b, at)) ? Cursors.SizeAll : null;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        Release();
    }

    /// <summary>What the release of the left button does: the drag, band or sizing under way ends, or it was a click.</summary>
    internal void Release()
    {
        if (_bandSizing is { } sized)
        {
            _bandSizing = null;
            ReleaseMouseCapture();
            InvalidateVisual();
            if (sized.Started && Design is { } sizing)
                sizing.SizeTablixBand(sized.Tablix.Tablix, sized.Axis, sized.Index,
                                      (sized.Axis == TablixAxis.Row ? sized.Delta.Y : sized.Delta.X) / Scale, free: Keyboard.Modifiers.HasFlag(ModifierKeys.Control));
            return;
        }
        if (_edge is { } edge)
        {
            _edge = null;
            ReleaseMouseCapture();
            InvalidateVisual();
            if (edge.Started && Design is { } sizing)
                sizing.SizePart(edge.Part, edge.Width ? edge.Delta.X / Scale : 0, edge.Width ? 0 : edge.Delta.Y / Scale);
            return;
        }
        if (_band is { } band)
        {
            _band = null;
            ReleaseMouseCapture();
            InvalidateVisual();
            if (Design is not { } selecting) return;
            Point a = ToInches(band.Start), b = ToInches(band.End);
            if (band.Started) selecting.SelectArea(new LayoutRect(a.X, a.Y, b.X - a.X, b.Y - a.Y), band.Add);
            else if (band.OnNothing && !band.Add) selecting.SelectedPart = selecting.PartAt(a.X, a.Y);   // a click on empty space
            return;
        }
        if (_drag is not { } drag) return;
        _drag = null;
        ReleaseMouseCapture();
        InvalidateVisual();
        if (Design is not { } design) return;
        if (!drag.Started)
        {
            if (design.SelectedItems.Count > 1) design.Select(drag.Box.Item);          // a click on one of several: that one alone
            return;
        }
        if (Guided(drag) is not { } guided || guided.Deltas.IsEmpty) return;

        GuidedDrag d = guided.Deltas;
        design.Place([.. guided.Boxes.Select(b => b.Item)], d.Left, d.Top, d.Width, d.Height, snap: false);
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);
        if (e.Key is Key.LeftCtrl or Key.RightCtrl && _drag is { Started: true }) InvalidateVisual();   // the snaplines are back
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (_drag is null && _band is null && _edge is null && _bandSizing is null) return;
        _drag = null;                                      // captured elsewhere (Alt+Tab...): the drag or band is dropped
        _band = null;
        _edge = null;
        _bandSizing = null;
        InvalidateVisual();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (Design is not { } design) return;
        if (e.Key is Key.LeftCtrl or Key.RightCtrl && _drag is { Started: true })
        {
            InvalidateVisual();                                // free: the snaplines go
            return;
        }
        if (e.Key == Key.Escape && (_drag is not null || _band is not null || _edge is not null || _bandSizing is not null))
        {
            _drag = null;
            _band = null;
            _edge = null;
            _bandSizing = null;
            ReleaseMouseCapture();
            InvalidateVisual();
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Delete && design.CanRemoveSelection)
        {
            design.RemoveSelected();
            e.Handled = true;
            return;
        }
        if (MovableSet().Count == 0) return;

        // Arrows move the selection by a grid step; with Shift they size it (right and down grow).
        double step = DesignViewModel.Snap;
        (double x, double y) = e.Key switch { Key.Left => (-step, 0.0), Key.Right => (step, 0.0), Key.Up => (0.0, -step), Key.Down => (0.0, step), _ => (0.0, 0.0) };
        if (x == 0 && y == 0) return;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) design.Place(design.SelectedItems, 0, 0, x, y);
        else design.Place(design.SelectedItems, x, y);
        e.Handled = true;
    }

    // The handles of the item selected alone, the outlines of a drag under way (where the items land, before the snap)
    // and the rubber band.
    private void DrawEditing(DrawingContext dc, Brush accent)
    {
        var dashed = new Pen(accent, 1.5) { DashStyle = DashStyles.Dash };
        if (_band is { Started: true } band)
        {
            var offset = new Vector(Gutter + PageMargin, PageMargin);
            dc.DrawRectangle(BandFill, new Pen(accent, 1) { DashStyle = DashStyles.Dash }, new Rect(band.Start - offset, band.End - offset));
            return;
        }
        if (_drag is { Started: true } drag)
        {
            if (Guided(drag) is not { } guided) return;
            GuidedDrag d = guided.Deltas;
            foreach (LayoutBox moving in guided.Boxes)
            {
                LayoutRect r = moving.Rect.Normalized;
                dc.DrawRectangle(null, dashed, ToRect(new LayoutRect(r.X + d.Left, r.Y + d.Top,
                    Math.Max(DesignViewModel.MinimumSize, r.Width + d.Width), Math.Max(DesignViewModel.MinimumSize, r.Height + d.Height))));
            }
            foreach (GuideLine line in d.Lines)
            {
                Rect l = ToRect(line.Vertical ? new LayoutRect(line.At, line.From, 0, line.To - line.From) : new LayoutRect(line.From, line.At, line.To - line.From, 0));
                dc.DrawLine(GuidePen, l.TopLeft, l.BottomRight);
            }
            return;
        }
        foreach (LayoutBox box in MovableSet())
            foreach (var (_, rect) in Grips(box))
                dc.DrawRectangle(Brushes.White, new Pen(accent, 1), rect);
    }

    // ================= The page setup and the bands =================

    private const double EdgeReach = 3;                     // pixels either side of a band's edge that grab it

    private static readonly Pen SpillPen = Frozen(new Pen(Frozen(new SolidColorBrush(Color.FromRgb(0xD9, 0x3B, 0x3B))), 1.5) { DashStyle = DashStyles.Dash });
    private static readonly Pen PrintablePen = Frozen(new Pen(Frozen(new SolidColorBrush(Color.FromRgb(0x9A, 0x9A, 0x9A))), 1) { DashStyle = DashStyles.DashDot });

    // A band's bottom edge (its height) or the right edge of the bands (the body's width) being dragged.
    private sealed record EdgeDrag(DesignPart Part, bool Width, Point Start)
    {
        public Vector Delta { get; set; }
        public bool Started { get; set; }
    }

    private EdgeDrag? _edge;

    // The edge under the pointer: a band's bottom (from the gutter to its right end), or the right end of the bands.
    private (DesignPart Part, bool Width)? EdgeAt(Point p)
    {
        if (Layout is not { } layout || layout.Bands.Count == 0) return null;
        Point at = ToInches(p);
        double reach = EdgeReach / Scale;
        foreach (LayoutBand band in layout.Bands)
            if (Math.Abs(at.Y - band.Rect.Bottom) <= reach && at.X >= -Gutter / Scale && at.X <= band.Rect.Right + reach)
                return (DesignViewModel.PartOf(band.Area), false);
        if (Math.Abs(at.X - layout.Width) <= reach && at.Y >= 0 && at.Y <= layout.Height) return (DesignPart.Body, true);
        return null;
    }

    // The part selected outlined; the width the page leaves the body (the page less its margins and column spacing),
    // dashed: red where the body passes it, else grey.
    private void DrawParts(DrawingContext dc, DesignViewModel design, DesignLayout layout, Brush accent)
    {
        if (design.SelectedPart is { } part)
        {
            var pen = new Pen(accent, 2);
            if (part == DesignPart.Page && layout.Bands.Count > 0)
                dc.DrawRectangle(null, pen, Inflate(new Rect(0, 0, layout.Width * Scale, layout.Height * Scale), 3));
            else if (design.BandOf(part) is { } band)
                dc.DrawRectangle(null, pen, Inflate(ToRect(band.Rect), 1.5));
        }

        // Down to the end of the surface: a click left of it is on the page, right of it on nothing (DesignViewModel.PartAt).
        double x = layout.Fit.Printable * Scale;
        double bottom = Math.Max(layout.Height * Scale + PageMargin / 2, RenderSize.Height - 1.5 * PageMargin);
        dc.DrawLine(layout.Fit.Fits ? PrintablePen : SpillPen, new Point(x, -PageMargin / 2), new Point(x, bottom));
        FormattedText label = PageWidthLabel(layout.Fit);
        dc.DrawRectangle(HandleLabelBrush, null, new Rect(x + 3, -PageMargin + 2, label.Width + 4, label.Height));
        dc.DrawText(label, new Point(x + 5, -PageMargin + 2));
    }

    private FormattedText PageWidthLabel(PageFit fit) =>
        Text(fit.Fits ? "page width" : "page width (the body passes it)", 10, fit.Fits ? DarkText : SpillPen.Brush);

    // The edge being dragged, where it lands (before the snap).
    private void DrawEdge(DrawingContext dc, Brush accent)
    {
        if (_edge is not { Started: true } edge || Layout is not { } layout) return;
        var dashed = new Pen(accent, 1.5) { DashStyle = DashStyles.Dash };
        if (edge.Width)
        {
            double x = layout.Width * Scale + edge.Delta.X;
            dc.DrawLine(dashed, new Point(x, 0), new Point(x, layout.Height * Scale));
        }
        else if (Design?.BandOf(edge.Part) is { } band)
        {
            double y = band.Rect.Bottom * Scale + edge.Delta.Y;
            dc.DrawLine(dashed, new Point(-Gutter, y), new Point(layout.Width * Scale, y));
        }
    }

    // ================= Fields and parameters dropped from the report data =================

    // Where the field or parameter dragged over the surface would land, drawn until the drop or the drag leaves.
    private DataDrop? _dropTarget;

    private static DataNode? Dragged(DragEventArgs e) =>
        e.Data.GetData(typeof(DataNode)) is DataNode { Kind: DataNodeKind.Field or DataNodeKind.Parameter } node ? node : null;

    protected override void OnDragOver(DragEventArgs e)
    {
        base.OnDragOver(e);
        DataDrop? target = null;
        if (Dragged(e) is { } node && Design is { } design)
        {
            Point at = ToInches(e.GetPosition(this));
            target = design.DropTarget(node, at.X, at.Y);
        }
        e.Effects = target is null ? DragDropEffects.None : DragDropEffects.Copy;
        e.Handled = true;
        if (target != _dropTarget)
        {
            _dropTarget = target;
            InvalidateVisual();
        }
    }

    protected override void OnDragLeave(DragEventArgs e)
    {
        base.OnDragLeave(e);
        _dropTarget = null;
        InvalidateVisual();
    }

    protected override void OnDrop(DragEventArgs e)
    {
        base.OnDrop(e);
        _dropTarget = null;
        InvalidateVisual();
        if (Dragged(e) is not { } node || Design is not { } design) return;
        Focus();
        Point at = ToInches(e.GetPosition(this));
        design.DropData(node, at.X, at.Y);      // the outcome, or why not, in the status bar
        e.Handled = true;
    }

    /// <summary>Shows where a drag would land, as while dragging (the <c>--drop-hover</c> capture switch); null clears it.</summary>
    public void ShowDropTarget(DataDrop? drop)
    {
        _dropTarget = drop;
        InvalidateVisual();
    }

    // The cell or the new textbox's place, dashed, with what the drop writes above it.
    private void DrawDrop(DrawingContext dc, DataDrop drop)
    {
        Rect r = ToRect(drop.Target);
        dc.DrawRectangle(HighlightFill, new Pen(HighlightPen.Brush, 2) { DashStyle = DashStyles.Dash }, r);
        FormattedText label = Text(drop.Description, 11, DarkText);
        var at = new Point(r.X, Math.Max(-PageMargin + 2, r.Y - label.Height - 4));
        dc.DrawRoundedRectangle(HandleLabelBrush, BlockPen, new Rect(at.X - 3, at.Y - 1, label.Width + 6, label.Height + 2), 2, 2);
        dc.DrawText(label, at);
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        if (Design is { } design && Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            design.Zoom = Math.Clamp(Math.Round(design.Zoom * (e.Delta > 0 ? 1.1 : 1 / 1.1), 2), 0.25, 4);
            e.Handled = true;
            return;
        }
        base.OnMouseWheel(e);
    }

    private static void OnDesignChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var surface = (DesignSurface)d;
        if (e.OldValue is DesignViewModel old) old.PropertyChanged -= surface.OnDesignPropertyChanged;
        if (e.NewValue is DesignViewModel design) design.PropertyChanged += surface.OnDesignPropertyChanged;
        surface.InvalidateMeasure();
        surface.InvalidateVisual();
    }

    private void OnDesignPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(DesignViewModel.Layout):
                _images.Clear();
                InvalidateMeasure();
                InvalidateVisual();
                break;
            case nameof(DesignViewModel.Zoom):
            case nameof(DesignViewModel.SelectedPart):
                InvalidateMeasure();
                InvalidateVisual();
                break;
            case nameof(DesignViewModel.SelectedItem):
            case nameof(DesignViewModel.SelectedItems):
            case nameof(DesignViewModel.SelectedGroup):
            case nameof(DesignViewModel.SelectedLines):
            case nameof(DesignViewModel.Highlighted):
            case nameof(DesignViewModel.DisplayVersion):
                InvalidateVisual();
                break;
        }
    }

    private void DrawBands(DrawingContext dc, DesignLayout layout)
    {
        foreach (LayoutBand band in layout.Bands)
        {
            Rect rect = ToRect(band.Rect);
            dc.DrawRectangle(PageBrush, BandPen, rect);

            FormattedText title = Text(band.Title, 10, (Brush)(TryFindResource("FgMutedBrush") ?? Brushes.Gray));
            if (rect.Height < title.Width + 4) continue;
            dc.PushTransform(new TranslateTransform(-Gutter + 4, rect.Y + 4 + title.Width));
            dc.PushTransform(new RotateTransform(-90));
            dc.DrawText(title, new Point(0, 0));
            dc.Pop();
            dc.Pop();
        }
    }

    private void DrawItem(DrawingContext dc, DesignViewModel design, LayoutBox box)
    {
        RdlReportItem item = box.Item;
        Rect rect = ToRect(box.Rect.Normalized);
        RdlStyle style = item.Style;

        switch (item.Kind)
        {
            case "Line":
                RdlBorder line = style.Border(RdlSide.Top);
                var linePen = new Pen(RdlBrushes.Color(line.Color) ?? Brushes.Black, Math.Max(0.5, RdlBrushes.Dips(line.Width, Scale)));
                if (line.Style is "Dotted") linePen.DashStyle = DashStyles.Dot;
                else if (line.Style is "Dashed") linePen.DashStyle = DashStyles.Dash;
                dc.DrawLine(linePen, new Point(box.Rect.X * Scale, box.Rect.Y * Scale), new Point(box.Rect.Right * Scale, box.Rect.Bottom * Scale));
                return;

            case "Textbox":
            case "Rectangle":
            case "List":
                if (RdlBrushes.Color(style.BackgroundColor) is { } fill) dc.DrawRectangle(fill, null, rect);
                if (item.Kind == "Textbox") DrawText(dc, design, item, rect);
                DrawBorders(dc, style, rect, box.InCell);
                return;

            case "Image":
                DrawImage(dc, design, item, rect, style);
                return;

            case "Tablix":
                dc.DrawRectangle(null, OutlinePen, rect);
                return;

            default:                                        // Chart, GaugePanel, Map, Subreport, 2005 Table and Matrix...
                dc.DrawRectangle(BlockBrush, BlockPen, rect);
                DrawCaption(dc, $"{item.Kind}  {item.Name}", rect);
                return;
        }
    }

    private void DrawText(DrawingContext dc, DesignViewModel design, RdlReportItem item, Rect rect)
    {
        IReadOnlyList<RdlTextRun> runs = item.TextRuns;
        if (runs.Count == 0) return;

        var text = new StringBuilder();
        var ranges = new List<(int Start, int Length, RdlStyle Style)>();
        int paragraph = runs[0].Paragraph;
        foreach (RdlTextRun run in runs)
        {
            if (run.Paragraph != paragraph)
            {
                text.Append('\n');
                paragraph = run.Paragraph;
            }
            string shown = design.DisplayText(run.Value);
            ranges.Add((text.Length, shown.Length, run.Style));
            text.Append(shown);
        }
        if (text.Length == 0) return;

        RdlStyle boxStyle = item.Style;
        double left = RdlBrushes.Dips(boxStyle.Padding(RdlSide.Left), Scale), right = RdlBrushes.Dips(boxStyle.Padding(RdlSide.Right), Scale);
        double top = RdlBrushes.Dips(boxStyle.Padding(RdlSide.Top), Scale), bottom = RdlBrushes.Dips(boxStyle.Padding(RdlSide.Bottom), Scale);
        double width = rect.Width - left - right, height = rect.Height - top - bottom;
        if (width < 1 || height < 1) return;

        RdlStyle first = ranges[0].Style;
        // FormattedText leaves out a line taller than MaxTextHeight altogether; SSRS and the Visual Studio designer clip
        // it at the box instead. Many D365 boxes are shorter than one line of their font (0.125in for 8pt Segoe UI), so
        // the first line always gets room and the clip below cuts what overflows.
        double oneLine = ranges.Max(r => RdlBrushes.Family(r.Style.FontFamily).LineSpacing * FontDips(r.Style));
        var formatted = new FormattedText(text.ToString(), CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                                          Typeface(first), FontDips(first), RdlBrushes.Color(first.Color) ?? Brushes.Black, PixelsPerDip)
        {
            MaxTextWidth = width,
            MaxTextHeight = Math.Max(height, oneLine + 0.5),
            Trimming = TextTrimming.CharacterEllipsis,
            TextAlignment = runs[0].ParagraphStyle.TextAlign switch
            {
                "Center" => TextAlignment.Center,
                "Right" => TextAlignment.Right,
                _ => TextAlignment.Left,
            },
        };
        foreach ((int start, int length, RdlStyle runStyle) in ranges.Skip(1))
        {
            if (length == 0) continue;
            formatted.SetFontFamily(RdlBrushes.Family(runStyle.FontFamily), start, length);
            formatted.SetFontSize(FontDips(runStyle), start, length);
            formatted.SetFontWeight(RdlBrushes.Weight(runStyle.FontWeight), start, length);
            formatted.SetFontStyle(RdlBrushes.Style(runStyle.FontStyle), start, length);
            formatted.SetForegroundBrush(RdlBrushes.Color(runStyle.Color) ?? Brushes.Black, start, length);
        }
        foreach ((int start, int length, RdlStyle runStyle) in ranges)
        {
            if (length > 0 && runStyle.TextDecoration == "Underline") formatted.SetTextDecorations(TextDecorations.Underline, start, length);
        }

        double offset = boxStyle.VerticalAlign switch
        {
            "Middle" => Math.Max(0, (height - formatted.Height) / 2),
            "Bottom" => Math.Max(0, height - formatted.Height),
            _ => 0,
        };
        dc.PushClip(new RectangleGeometry(rect));
        dc.DrawText(formatted, new Point(rect.X + left, rect.Y + top + offset));
        dc.Pop();
    }

    private void DrawBorders(DrawingContext dc, RdlStyle style, Rect rect, bool inCell)
    {
        bool any = false;
        foreach (RdlSide side in new[] { RdlSide.Top, RdlSide.Bottom, RdlSide.Left, RdlSide.Right })
        {
            RdlBorder border = style.Border(side);
            if (!border.IsVisible) continue;
            any = true;
            var pen = new Pen(RdlBrushes.Color(border.Color) ?? Brushes.Black, Math.Max(0.5, RdlBrushes.Dips(border.Width, Scale)));
            if (border.Style == "Dotted") pen.DashStyle = DashStyles.Dot;
            else if (border.Style == "Dashed") pen.DashStyle = DashStyles.Dash;
            (Point a, Point b) = side switch
            {
                RdlSide.Top => (rect.TopLeft, rect.TopRight),
                RdlSide.Bottom => (rect.BottomLeft, rect.BottomRight),
                RdlSide.Left => (rect.TopLeft, rect.BottomLeft),
                _ => (rect.TopRight, rect.BottomRight),
            };
            dc.DrawLine(pen, a, b);
        }
        if (!any && !inCell) dc.DrawRectangle(null, OutlinePen, rect);    // the designer's faint outline of a borderless item
    }

    private void DrawImage(DrawingContext dc, DesignViewModel design, RdlReportItem item, Rect rect, RdlStyle style)
    {
        ImageSource? image = EmbeddedImage(design, item);
        if (image is null)
        {
            dc.DrawRectangle(BlockBrush, BlockPen, rect);
            DrawCaption(dc, $"Image  {item.Name}", rect);
            return;
        }

        string sizing = item.Property("Sizing") ?? "AutoSize";
        Rect target = rect;
        if (sizing is "FitProportional" or "AutoSize" && image.Width > 0 && image.Height > 0)
        {
            double scale = Math.Min(rect.Width / image.Width, rect.Height / image.Height);
            if (sizing == "AutoSize") scale = Math.Min(scale, Scale / 96);
            target = new Rect(rect.X, rect.Y, image.Width * scale, image.Height * scale);
        }
        dc.PushClip(new RectangleGeometry(rect));
        dc.DrawImage(image, target);
        dc.Pop();
        DrawBorders(dc, style, rect, inCell: false);
    }

    private ImageSource? EmbeddedImage(DesignViewModel design, RdlReportItem item)
    {
        if (_images.TryGetValue(item.Element, out ImageSource? cached)) return cached;

        ImageSource? image = null;
        if (string.Equals(item.Property("Source"), "Embedded", StringComparison.OrdinalIgnoreCase)
            && design.Document?.FindEmbeddedImage(item.Property("Value") ?? string.Empty)?.Data is { } data)
        {
            try
            {
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.StreamSource = new MemoryStream(data);
                bitmap.EndInit();
                bitmap.Freeze();
                image = bitmap;
            }
            catch (Exception ex) when (ex is NotSupportedException or FileFormatException or InvalidOperationException)
            {
            }
        }
        _images[item.Element] = image;
        return image;
    }

    /// <summary>
    /// The bars beside a tablix, as Visual Studio draws them: the corner (the tablix itself), one strip per body row on the
    /// left and per column above (filled when the row or column itself is selected, not the items of its cells), the groups
    /// as brackets inside them, a details row marked with three lines; each group path also labelled beside its strip.
    /// </summary>
    private void DrawHandles(DrawingContext dc, DesignViewModel design, TablixLayout tablix, Brush accent)
    {
        Brush selectedFill = accent.Clone();
        selectedFill.Opacity = 0.45;
        dc.DrawRectangle(IsSelected(design, tablix.Tablix) ? selectedFill : HandleBrush, BlockPen, Corner(tablix));
        for (int i = 0; i < tablix.Rows.Count; i++)
        {
            Rect strip = RowBar(tablix, i);
            dc.DrawRectangle(BandSelected(design, tablix, TablixAxis.Row, i) ? selectedFill : HandleBrush, BlockPen, strip);
            if (tablix.Rows[i].Details) DrawDetailsMark(dc, strip);
            DrawLabel(dc, tablix, TablixAxis.Row, i);
        }
        for (int i = 0; i < tablix.Columns.Count; i++)
        {
            Rect strip = ColumnBar(tablix, i);
            dc.DrawRectangle(BandSelected(design, tablix, TablixAxis.Column, i) ? selectedFill : HandleBrush, BlockPen, strip);
            DrawLabel(dc, tablix, TablixAxis.Column, i);
        }
        DrawBrackets(dc, tablix, TablixAxis.Row);
        DrawBrackets(dc, tablix, TablixAxis.Column);
        if (design.SelectedGroup is { } group && group.Tablix.Element == tablix.Tablix.Element)
        {
            // The group selected: its rows (columns) outlined.
            (int first, int last) = DesignViewModel.GroupLines(group);
            if (Span(tablix, group.Axis, first, last) is { } span) dc.DrawRectangle(BandFill, new Pen(accent, 2), span);
        }
        if (design.SelectedLines is { } lines && lines.Tablix.Element == tablix.Tablix.Element)
        {
            // The rows (columns) selected: each outlined from side to side, its cells not.
            foreach (int index in lines.Indexes)
                if (Span(tablix, lines.Axis, index, index) is { } span) dc.DrawRectangle(BandFill, new Pen(accent, 2), span);
        }
        if (_bandSizing is { Started: true } sizing && sizing.Tablix.Tablix.Element == tablix.Tablix.Element)
        {
            Rect r = ToRect(tablix.Rect), bar = sizing.Axis == TablixAxis.Row ? RowBar(tablix, sizing.Index) : ColumnBar(tablix, sizing.Index);
            var dashed = new Pen(accent, 1.5) { DashStyle = DashStyles.Dash };
            if (sizing.Axis == TablixAxis.Row)
                dc.DrawLine(dashed, new Point(bar.Left, bar.Bottom + sizing.Delta.Y), new Point(r.Right, bar.Bottom + sizing.Delta.Y));
            else
                dc.DrawLine(dashed, new Point(bar.Right + sizing.Delta.X, bar.Top), new Point(bar.Right + sizing.Delta.X, r.Bottom));
        }
    }

    // The group path beside a row's bar (above a column's) and the box around it; null when there is no room for it.
    private (FormattedText Text, Rect Box)? Label(TablixLayout tablix, TablixAxis axis, int index)
    {
        bool row = axis == TablixAxis.Row;
        Rect strip = row ? RowBar(tablix, index) : ColumnBar(tablix, index);
        FormattedText label = Text((row ? tablix.Rows : tablix.Columns)[index].Groups, 10, DarkText);
        Point at;
        if (row)
        {
            // Left of the strip, cut short when the space up to the control's left edge is narrower (a tablix at
            // Left 0 leaves only the gutter); the full path is in the properties.
            double room = strip.X + Gutter + PageMargin - 10;
            if (room < 12) return null;
            if (label.Width > room)
            {
                label.MaxTextWidth = room;
                label.MaxLineCount = 1;
                label.Trimming = TextTrimming.CharacterEllipsis;
            }
            at = new Point(strip.X - label.Width - 6, strip.Y + (strip.Height - label.Height) / 2);
        }
        else
        {
            if (label.Width + 6 > strip.Width || tablix.Columns[index].Path.Count == 0) return null;
            at = new Point(strip.X + (strip.Width - label.Width) / 2, strip.Y - label.Height - 3);
        }
        return (label, new Rect(at.X - 3, at.Y - 1, label.Width + 6, label.Height + 2));
    }

    private void DrawLabel(DrawingContext dc, TablixLayout tablix, TablixAxis axis, int index)
    {
        if (Label(tablix, axis, index) is not { } label) return;
        dc.DrawRoundedRectangle(HandleLabelBrush, BlockPen, label.Box, 2, 2);
        dc.DrawText(label.Text, new Point(label.Box.X + 3, label.Box.Y + 1));
    }

    private const int BracketDepth = 3;                     // the nested groups drawn as brackets in a bar
    private const double BracketStep = 3;

    private static double BracketPlace(int depth) => 2 + depth * BracketStep;

    // Three short lines across a details row's strip.
    private static void DrawDetailsMark(DrawingContext dc, Rect strip)
    {
        double middle = strip.Y + strip.Height / 2;
        for (int k = -1; k <= 1; k++)
            dc.DrawLine(BracketPen, new Point(strip.X + 2, middle + k * 2.5), new Point(strip.Right - 2, middle + k * 2.5));
    }

    // A bracket per group (details groups apart: their rows are marked), nested groups further in.
    private void DrawBrackets(DrawingContext dc, TablixLayout tablix, TablixAxis axis)
    {
        IReadOnlyList<TablixBand> bands = axis == TablixAxis.Row ? tablix.Rows : tablix.Columns;
        for (int depth = 0; depth < BracketDepth; depth++)
        {
            for (int first = 0; first < bands.Count;)
            {
                TablixBand band = bands[first];
                int last = first;
                while (last + 1 < bands.Count && bands[last + 1].Path.Count > depth && band.Path.Count > depth
                       && bands[last + 1].Path.Take(depth + 1).SequenceEqual(band.Path.Take(depth + 1)))
                    last++;
                bool details = band.Details && depth == band.Path.Count - 1;
                if (band.Path.Count > depth && !details)
                {
                    Rect a = axis == TablixAxis.Row ? RowBar(tablix, first) : ColumnBar(tablix, first);
                    Rect b = axis == TablixAxis.Row ? RowBar(tablix, last) : ColumnBar(tablix, last);
                    double at = BracketPlace(depth), tick = 2;
                    if (axis == TablixAxis.Row)
                    {
                        double x = a.X + at;
                        dc.DrawLine(BracketPen, new Point(x, a.Top + 2), new Point(x, b.Bottom - 2));
                        dc.DrawLine(BracketPen, new Point(x, a.Top + 2), new Point(x + tick, a.Top + 2));
                        dc.DrawLine(BracketPen, new Point(x, b.Bottom - 2), new Point(x + tick, b.Bottom - 2));
                    }
                    else
                    {
                        double y = a.Y + at;
                        dc.DrawLine(BracketPen, new Point(a.Left + 2, y), new Point(b.Right - 2, y));
                        dc.DrawLine(BracketPen, new Point(a.Left + 2, y), new Point(a.Left + 2, y + tick));
                        dc.DrawLine(BracketPen, new Point(b.Right - 2, y), new Point(b.Right - 2, y + tick));
                    }
                }
                first = last + 1;
            }
        }
    }

    // The row (column) is selected, or in the group selected; the items of its cells selected do not fill its bar.
    private static bool BandSelected(DesignViewModel design, TablixLayout tablix, TablixAxis axis, int index) =>
        design.SelectedGroup is { } group
            ? group.Axis == axis && (axis == TablixAxis.Row ? tablix.Rows : tablix.Columns)[index].Path.Contains(group.Name)
            : design.SelectedLines?.Holds(tablix.Tablix, axis, index) == true;

    // The bars' places, in surface coordinates before the page offset.
    private Rect Corner(TablixLayout tablix)
    {
        Rect r = ToRect(tablix.Rect);
        return new Rect(r.X - HandleSize - 2, r.Y - HandleSize - 2, HandleSize, HandleSize);
    }

    private Rect RowBar(TablixLayout tablix, int index) =>
        new(ToRect(tablix.Rect).X - HandleSize - 2, tablix.Rows[index].Start * Scale, HandleSize, tablix.Rows[index].Size * Scale);

    private Rect ColumnBar(TablixLayout tablix, int index) =>
        new(tablix.Columns[index].Start * Scale, ToRect(tablix.Rect).Y - HandleSize - 2, tablix.Columns[index].Size * Scale, HandleSize);

    private void DrawCaption(DrawingContext dc, string caption, Rect rect)
    {
        FormattedText text = Text(caption, 11, DarkText);
        text.MaxTextWidth = Math.Max(1, rect.Width - 8);
        text.MaxTextHeight = Math.Max(UiFace.FontFamily.LineSpacing * 11 + 0.5, rect.Height - 4); // one line at least, as in DrawText
        text.Trimming = TextTrimming.CharacterEllipsis;
        dc.PushClip(new RectangleGeometry(rect));
        dc.DrawText(text, new Point(rect.X + 4, rect.Y + 2));
        dc.Pop();
    }

    private FormattedText Text(string text, double size, Brush brush) =>
        new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, UiFace, size, brush, PixelsPerDip);

    private Typeface Typeface(RdlStyle style) =>
        new(RdlBrushes.Family(style.FontFamily), RdlBrushes.Style(style.FontStyle), RdlBrushes.Weight(style.FontWeight), FontStretches.Normal);

    /// <summary>The font size in DIPs at the current zoom (1pt = 1/72 in).</summary>
    private double FontDips(RdlStyle style) => Math.Max(1, RdlBrushes.Dips(style.FontSize, Scale));

    private Rect ToRect(LayoutRect r) => new(r.X * Scale, r.Y * Scale, Math.Max(0, r.Width * Scale), Math.Max(0, r.Height * Scale));

    private static Rect Inflate(Rect rect, double by)
    {
        rect.Inflate(by, by);
        return rect;
    }

    private static T Frozen<T>(T freezable) where T : Freezable
    {
        freezable.Freeze();
        return freezable;
    }
}
