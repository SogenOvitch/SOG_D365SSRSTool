using D365KnowledgeBase.Reports;

namespace D365SSRSTool.Core.Design;

/// <summary>
/// Where everything of a design section is drawn, in inches: the page header, body and footer one under the other
/// (as Visual Studio's designer shows them), and each item at its RDL position. Items in a tablix fill their cell;
/// a tablix is as large as its columns and rows, header columns and rows included.
/// </summary>
/// <remarks>
/// Pure geometry from the RDL, nothing rendered: the surface scales it, hit tests use it. Items of the 2005
/// <c>Table</c> and <c>Matrix</c> have no position in their cells, so those two are boxes without their contents.
/// </remarks>
public sealed class DesignLayout
{
    private readonly List<LayoutBox> _boxes = [];
    private readonly List<LayoutBand> _bands = [];
    private readonly List<TablixLayout> _tablixes = [];

    private DesignLayout()
    {
    }

    /// <summary>Header, body, footer, from the top; only those the section has.</summary>
    public IReadOnlyList<LayoutBand> Bands => _bands;

    /// <summary>Every item, parents before their children and siblings by ZIndex: drawing in this order puts the later ones on top.</summary>
    public IReadOnlyList<LayoutBox> Boxes => _boxes;

    public IReadOnlyList<TablixLayout> Tablixes => _tablixes;

    /// <summary>The width of the body.</summary>
    public double Width { get; private set; }

    /// <summary>Header, body and footer heights together.</summary>
    public double Height { get; private set; }

    /// <summary>Whether the body fits across the page, its margins and columns counted.</summary>
    public PageFit Fit { get; private set; } = new(8.5, 0, 0, 1, 0.5, 0);

    /// <summary>Right and bottom edges of everything, items that stick out of their band included.</summary>
    public double ExtentWidth { get; private set; }

    public double ExtentHeight { get; private set; }

    public static DesignLayout Build(RdlSection section)
    {
        var layout = new DesignLayout();
        layout.Lay(section);
        return layout;
    }

    /// <summary>The topmost item at a point (the last drawn there), or null.</summary>
    public LayoutBox? HitTest(double x, double y, double lineTolerance)
    {
        for (int i = _boxes.Count - 1; i >= 0; i--)
        {
            if (_boxes[i].HitTest(x, y, lineTolerance)) return _boxes[i];
        }
        return null;
    }

    /// <summary>Where an item is drawn, or null when it is not (an item of a 2005 table, for one).</summary>
    public LayoutBox? Find(RdlReportItem item) => _boxes.FirstOrDefault(b => b.Item.Element == item.Element);

    /// <summary>The tablix layout of the item, or of the nearest tablix around it; null outside any tablix.</summary>
    public TablixLayout? TablixAround(RdlReportItem item)
    {
        for (RdlReportItem? current = item; current is not null; current = current.Parent)
        {
            TablixLayout? tablix = _tablixes.FirstOrDefault(t => t.Tablix.Element == current.Element);
            if (tablix is not null) return tablix;
        }
        return null;
    }

    private void Lay(RdlSection section)
    {
        Width = Inches(section.Width);
        Fit = PageFit.Of(section);
        double y = 0;
        AddBand(section, RdlArea.PageHeader, section.PageHeader is not null, section.PageHeaderHeight, ref y);
        AddBand(section, RdlArea.Body, section.Body is not null, section.BodyHeight, ref y);
        AddBand(section, RdlArea.PageFooter, section.PageFooter is not null, section.PageFooterHeight, ref y);
        Height = y;
        ExtentWidth = Math.Max(ExtentWidth, Width);
        ExtentHeight = Math.Max(ExtentHeight, Height);
    }

    private void AddBand(RdlSection section, RdlArea area, bool present, string? heightText, ref double y)
    {
        if (!present) return;
        double height = Inches(heightText);
        _bands.Add(new LayoutBand(area, new LayoutRect(0, y, Width, height)));
        foreach (RdlReportItem item in section.Items.Where(i => i.Area == area).OrderBy(i => i.ZIndex)) AddItem(item, 0, y, 0, null);   // ZIndex: drawn later, on top
        y += height;
    }

    private void AddItem(RdlReportItem item, double originX, double originY, int depth, LayoutRect? cell)
    {
        LayoutRect rect = cell ?? new LayoutRect(originX + item.LeftInches, originY + item.TopInches, item.WidthInches, item.HeightInches);
        var box = new LayoutBox(item, rect, depth, cell is not null);
        _boxes.Add(box);
        Grow(rect);

        switch (item.Kind)
        {
            case "Tablix":
                AddTablix(box);
                break;
            case "Rectangle":
            case "List":                                    // 2005: a list holds positioned items, like a rectangle
                foreach (RdlReportItem child in item.Children.OrderBy(c => c.ZIndex)) AddItem(child, rect.X, rect.Y, depth + 1, null);
                break;
        }
    }

    private void AddTablix(LayoutBox box)
    {
        RdlTablix tablix = box.Item.AsTablix()!;
        double[] columnWidths = tablix.ColumnWidths.Select(Inches).ToArray();
        double[] rowHeights = tablix.RowHeights.Select(Inches).ToArray();
        IReadOnlyList<RdlTablixMember> rowMembers = tablix.RowMembers, columnMembers = tablix.ColumnMembers;

        var rowHeaderWidths = new List<double>();
        HeaderLevels(rowMembers, 0, rowHeaderWidths);
        var columnHeaderHeights = new List<double>();
        HeaderLevels(columnMembers, 0, columnHeaderHeights);

        double x0 = box.Rect.X, y0 = box.Rect.Y;
        double bodyX = x0 + rowHeaderWidths.Sum(), bodyY = y0 + columnHeaderHeights.Sum();
        double[] columnX = Offsets(bodyX, columnWidths), rowY = Offsets(bodyY, rowHeights);

        var rect = new LayoutRect(x0, y0, bodyX - x0 + columnWidths.Sum(), bodyY - y0 + rowHeights.Sum());
        _boxes[_boxes.Count - 1] = box with { Rect = rect };
        Grow(rect);

        var cells = new List<LayoutRect>();
        int depth = box.Depth + 1;

        // Corner: one row per column header level, one cell per row header level.
        double[] cornerX = Offsets(x0, rowHeaderWidths.ToArray()), cornerY = Offsets(y0, columnHeaderHeights.ToArray());
        foreach (IReadOnlyList<RdlTablixCell> row in tablix.CornerRows)
        {
            foreach (RdlTablixCell cell in row)
            {
                if (cell.Row >= columnHeaderHeights.Count || cell.Column >= rowHeaderWidths.Count) continue;
                var cellRect = new LayoutRect(cornerX[cell.Column], cornerY[cell.Row],
                                              Span(rowHeaderWidths, cell.Column, cell.ColSpan), Span(columnHeaderHeights, cell.Row, cell.RowSpan));
                cells.Add(cellRect);
                if (cell.Content is { } content) AddItem(content, 0, 0, depth, cellRect);
            }
        }

        // Headers: each spans the body rows (columns) of its leaves, at its header level.
        int leaf = 0;
        foreach (RdlTablixMember member in rowMembers)
            AddHeaders(member, 0, ref leaf, depth, cells, (level, first, count, size) =>
                new LayoutRect(x0 + rowHeaderWidths.Take(level).Sum(), At(rowY, first), size, Span(rowHeights, first, count)));
        leaf = 0;
        foreach (RdlTablixMember member in columnMembers)
            AddHeaders(member, 0, ref leaf, depth, cells, (level, first, count, size) =>
                new LayoutRect(At(columnX, first), y0 + columnHeaderHeights.Take(level).Sum(), Span(columnWidths, first, count), size));

        // Body cells.
        foreach (IReadOnlyList<RdlTablixCell> row in tablix.Rows)
        {
            foreach (RdlTablixCell cell in row)
            {
                if (cell.Row >= rowHeights.Length || cell.Column >= columnWidths.Length) continue;
                var cellRect = new LayoutRect(columnX[cell.Column], rowY[cell.Row],
                                              Span(columnWidths, cell.Column, cell.ColSpan), Span(rowHeights, cell.Row, cell.RowSpan));
                if (cell.Content is not { } content) continue;          // covered by a spanning cell
                cells.Add(cellRect);
                AddItem(content, 0, 0, depth, cellRect);
            }
        }

        _tablixes.Add(new TablixLayout(box.Item, rect, cells,
                                       LeafBands(tablix.RowLeaves, rowY, rowHeights), LeafBands(tablix.ColumnLeaves, columnX, columnWidths)));
    }

    /// <summary>The width (rows) or height (columns) of each header level: the largest header size met at that level.</summary>
    private static void HeaderLevels(IReadOnlyList<RdlTablixMember> members, int level, List<double> sizes)
    {
        foreach (RdlTablixMember member in members)
        {
            int next = level;
            if (member.HeaderSize is not null)
            {
                while (sizes.Count <= level) sizes.Add(0);
                sizes[level] = Math.Max(sizes[level], Inches(member.HeaderSize));
                next = level + 1;
            }
            HeaderLevels(member.Children, next, sizes);
        }
    }

    private void AddHeaders(RdlTablixMember member, int level, ref int leaf, int depth, List<LayoutRect> cells,
                            Func<int, int, int, double, LayoutRect> place)
    {
        int first = leaf;
        int next = member.HeaderSize is null ? level : level + 1;
        if (member.IsLeaf) leaf++;
        else foreach (RdlTablixMember child in member.Children) AddHeaders(child, next, ref leaf, depth, cells, place);

        if (member.HeaderSize is null) return;
        LayoutRect cellRect = place(level, first, leaf - first, Inches(member.HeaderSize));
        cells.Add(cellRect);
        if (member.HeaderContent is { } content) AddItem(content, 0, 0, depth, cellRect);
    }

    private static List<TablixBand> LeafBands(IReadOnlyList<RdlTablixMember> leaves, double[] starts, double[] sizes)
    {
        var bands = new List<TablixBand>();
        for (int i = 0; i < leaves.Count && i < sizes.Length; i++)
        {
            var path = new List<string>();
            for (RdlTablixMember? member = leaves[i]; member is not null; member = member.Parent)
            {
                if (!member.IsStatic) path.Insert(0, member.GroupName!);
            }
            RdlTablixMember? group = leaves[i];
            while (group is { IsStatic: true }) group = group.Parent;
            bands.Add(new TablixBand(starts[i], sizes[i], path.Count == 0 ? "(static)" : string.Join(" / ", path))
            {
                Path = path,
                Details = group is not null && group.GroupExpressions.Count == 0,
            });
        }
        return bands;
    }

    private static double[] Offsets(double start, double[] sizes)
    {
        var offsets = new double[sizes.Length + 1];
        offsets[0] = start;
        for (int i = 0; i < sizes.Length; i++) offsets[i + 1] = offsets[i] + sizes[i];
        return offsets;
    }

    private static double At(double[] offsets, int index) => offsets[Math.Min(index, offsets.Length - 1)];

    private static double Span(IReadOnlyList<double> sizes, int first, int count)
    {
        double total = 0;
        for (int i = first; i < first + count && i < sizes.Count; i++) total += sizes[i];
        return total;
    }

    private void Grow(LayoutRect rect)
    {
        LayoutRect r = rect.Normalized;
        ExtentWidth = Math.Max(ExtentWidth, r.Right);
        ExtentHeight = Math.Max(ExtentHeight, r.Bottom);
    }

    private static double Inches(string? text) => RdlSize.TryParse(text!, out RdlSize size) ? size.Inches : 0;
}
