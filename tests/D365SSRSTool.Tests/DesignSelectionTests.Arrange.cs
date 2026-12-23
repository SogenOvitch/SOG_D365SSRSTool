using D365KnowledgeBase.Reports;
using D365SSRSTool.Core.ViewModels;

namespace D365SSRSTool.Tests;

/// <summary>Arranging the items selected: aligned and sized like the one clicked last, spaced evenly, brought to the front.</summary>
public sealed partial class DesignSelectionTests
{
    private static void SelectAll(DesignViewModel design, params string[] names)
    {
        design.Select(Item(design, names[0]));
        foreach (string name in names.Skip(1)) design.Select(Item(design, name), ItemSelection.Toggle);
    }

    [Fact]
    public async Task Items_are_aligned_and_sized_like_the_one_clicked_last()
    {
        DesignViewModel design = await OpenAsync();
        SelectAll(design, "D", "E");
        Assert.Null(design.Arrange(Arrangement.AlignLefts));
        Assert.Equal("0in", Text(design, "D", "Left"));
        Assert.Equal("Align lefts: 2 items", design.History.UndoTitle);
        Assert.Null(design.Arrange(Arrangement.AlignBottoms));
        Assert.Equal("3.25in", Text(design, "D", "Top"));
        Assert.Equal("0in", Text(design, "E", "Left"));                 // the item clicked last stays

        SelectAll(design, "C", "Panel");
        Assert.Null(design.Arrange(Arrangement.SameSize));
        Assert.Equal(("3in", "1in"), (Text(design, "C", "Width"), Text(design, "C", "Height")));
        Assert.Null(design.Arrange(Arrangement.AlignCenters));
        Assert.Equal("0in", Text(design, "C", "Left"));

        SelectAll(design, "Rule", "C");
        Assert.Null(design.Arrange(Arrangement.SameWidth));
        Assert.Equal("Same width: nothing to change.", design.Status);   // a line is not sized

        design.Select(Item(design, "C"));
        Assert.Equal("Align lefts: select 2 items or more.", design.Arrange(Arrangement.AlignLefts));
        design.Select(Item(design, "D1"));
        Assert.Equal("D1 fills its tablix cell: it is not arranged.", design.Arrange(Arrangement.BringToFront));
    }

    [Fact]
    public async Task Items_are_spaced_evenly()
    {
        DesignViewModel design = await OpenAsync();
        design.Place(Item(design, "D"), -0.5, 0);
        Assert.Equal("1.5in", Text(design, "D", "Left"));
        SelectAll(design, "C", "D");
        Assert.Equal("Space evenly across: select 3 items or more.", design.Arrange(Arrangement.SpaceAcross));
        SelectAll(design, "Rule", "D", "C");
        Assert.Null(design.Arrange(Arrangement.SpaceAcross));
        Assert.Equal(["0in", "2in", "4in"], new[] { "C", "D", "Rule" }.Select(n => Text(design, n, "Left")));   // 1in gaps
    }

    [Fact]
    public async Task Items_are_brought_to_the_front_and_sent_to_the_back_of_their_container()
    {
        DesignViewModel design = await OpenAsync();
        SelectAll(design, "C");
        Assert.Null(design.Arrange(Arrangement.BringToFront));
        Assert.Equal("5", Text(design, "C", "ZIndex"));
        Assert.Equal("1", Text(design, "Panel", "ZIndex"));
        Assert.Null(Text(design, "Lines", "ZIndex"));
        Assert.Equal("C", design.Layout!.Boxes.Where(b => b.Depth == 0 && b.Item.Area == RdlArea.Body).Last().Item.Name);   // drawn last, on top

        Assert.Null(design.Arrange(Arrangement.BringToFront));
        Assert.Equal("Bring to front: C already there.", design.Status);
        Assert.Null(design.Arrange(Arrangement.SendToBack));
        Assert.Null(Text(design, "C", "ZIndex"));
        Assert.Equal("1", Text(design, "Lines", "ZIndex"));
        Assert.Equal("Send to back: C", design.History.UndoTitle);
    }
}
