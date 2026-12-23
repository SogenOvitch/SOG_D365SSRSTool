using D365SSRSTool.Core.Design;
using D365SSRSTool.Core.ViewModels;

namespace D365SSRSTool.Tests;

/// <summary>Step A: snaplines and the grid for a drag, Ctrl free; several items sized at once; pasted items on top.</summary>
public sealed partial class DesignSelectionTests
{
    private const double Reach = 0.05, Grid = DesignViewModel.Snap;

    private static LayoutBox Box(DesignViewModel design, string name) => design.Layout!.Find(design.Document!.FindItem(name)!)!;

    [Fact]
    public async Task A_moved_edge_near_another_item_lands_on_its_snapline_and_Ctrl_moves_freely()
    {
        DesignViewModel design = await OpenAsync();
        LayoutRect c = Box(design, "C").Rect.Normalized;                         // C and D share their top; C ends at 1in, D starts at 2in

        GuidedDrag guided = SnapGuides.Find(design.Layout!, [Box(design, "D")], DragEdges.All, -0.97, 0.013, Reach, Grid, free: false);
        Assert.Equal((-1, 0), (Math.Round(guided.Left, 9), Math.Round(guided.Top, 9)));
        Assert.Contains(guided.Lines, l => l.Vertical && Math.Abs(l.At - c.Right) < 1e-9);
        Assert.Contains(guided.Lines, l => !l.Vertical && Math.Abs(l.At - c.Y) < 1e-9);

        GuidedDrag free = SnapGuides.Find(design.Layout!, [Box(design, "D")], DragEdges.All, -0.97, 0.013, Reach, Grid, free: true);
        Assert.Equal((-0.97, 0.013, 0), (free.Left, free.Top, free.Lines.Count));

        GuidedDrag onGrid = SnapGuides.Find(design.Layout!, [Box(design, "D")], DragEdges.All, 0.51, 0.3, 0.001, Grid, free: false);
        Assert.Equal((0.5, 0.3125), (Math.Round(onGrid.Left, 9), Math.Round(onGrid.Top, 9)));   // the key's edges on 1/32 in
        Assert.Empty(onGrid.Lines);
    }

    [Fact]
    public async Task A_sized_edge_lands_on_a_snapline_and_every_item_selected_is_sized_by_as_much()
    {
        DesignViewModel design = await OpenAsync();
        GuidedDrag guided = SnapGuides.Find(design.Layout!, [Box(design, "D")], DragEdges.Left, -0.98, 0, Reach, Grid, free: false);
        Assert.Equal((-1, 0, 1, 0), (Math.Round(guided.Left, 9), guided.Top, Math.Round(guided.Width, 9), guided.Height));

        Assert.Null(design.Place([design.Document!.FindItem("C")!, design.Document.FindItem("D")!], 0, 0, 0.5, 0, snap: false));
        Assert.Equal(("1.5in", "1.5in"), (design.Document.FindItem("C")!.Width, design.Document.FindItem("D")!.Width));
        Assert.Equal("Size of 2 items", design.History.UndoTitle);
    }

    [Fact]
    public async Task Pasted_items_go_on_top_of_their_container_in_the_order_copied()
    {
        DesignViewModel design = await OpenAsync();
        Assert.Null(design.Paste(Copy(design, "C", "E")));
        int Z(string name) => int.TryParse(design.Document!.FindItem(name)!.Element.SelectSingleNode("*[local-name()='ZIndex']")?.InnerText, out int z) ? z : 0;
        int highest = new[] { "Panel", "C", "D", "E", "Rule" }.Max(Z);
        Assert.Equal((highest + 1, highest + 2), (Z("C1"), Z("E1")));
    }
}
