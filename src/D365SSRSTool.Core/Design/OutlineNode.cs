using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using D365KnowledgeBase.Reports;
using WpfKit.Search;

namespace D365SSRSTool.Core.Design;

/// <summary>
/// A node of the design outline: the page setup, a band (no item), a report item with the items inside it, or a tablix
/// group with its subgroups and the items of its rows.
/// </summary>
public sealed partial class OutlineNode : ObservableObject, ISearchableNode
{
    public OutlineNode(string title, RdlReportItem? item, OutlineNode? parent)
    {
        Title = title;
        Item = item;
        Parent = parent;
    }

    public string Title { get; }

    public RdlReportItem? Item { get; }

    public OutlineNode? Parent { get; }

    /// <summary>The page setup or band the node stands for; null for an item, a group or a section.</summary>
    public DesignPart? Part { get; init; }

    /// <summary>The report section a page, band or section node is of, from 0.</summary>
    public int Section { get; init; }

    /// <summary>The tablix group the node stands for; null for any other.</summary>
    public TablixGroup? Group { get; init; }

    /// <summary>What it is, beside its title: <c>Textbox</c>, <c>Row group (details)</c>; null for a part or a section.</summary>
    public string? Kind => Item?.Kind ?? Group?.Kind;

    public ObservableCollection<OutlineNode> Children { get; } = [];

    [ObservableProperty]
    public partial bool IsExpanded { get; set; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    /// <summary>One of several items selected (the design's <c>SelectedItems</c>): drawn as selected beside the tree's own selection.</summary>
    [ObservableProperty]
    public partial bool IsInSelection { get; set; }

    [ObservableProperty]
    public partial bool IsMatch { get; set; }

    [ObservableProperty]
    public partial bool IsShown { get; set; } = true;

    public override string ToString() => Title;
}
