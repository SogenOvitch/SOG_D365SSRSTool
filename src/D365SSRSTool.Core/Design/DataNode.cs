using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using D365KnowledgeBase.Reports;
using WpfKit.Search;

namespace D365SSRSTool.Core.Design;

/// <summary>
/// A node of the report data panel: a dataset or the parameters folder (<see cref="Kind"/> <see cref="DataNodeKind.Folder"/>),
/// or a field or parameter with the items that use it.
/// </summary>
public sealed partial class DataNode : ObservableObject, ISearchableNode
{
    public DataNode(DataNodeKind kind, string name, string? detail, string? dataSet)
    {
        Kind = kind;
        Name = name;
        Detail = detail;
        DataSet = dataSet;
    }

    public DataNodeKind Kind { get; }

    /// <summary>The dataset or parameters folder a field or parameter is in.</summary>
    public DataNode? Parent { get; init; }

    public string Name { get; }

    /// <summary>The field's type (<c>System.String</c>...) or the parameter's data type.</summary>
    public string? Detail { get; }

    /// <summary>The dataset a field belongs to.</summary>
    public string? DataSet { get; }

    /// <summary>A field's caption as the report element holds it: a label id (<c>@SYS7576</c>) or text; null when it has none.</summary>
    public string? Caption { get; init; }

    /// <summary>A dataset (not the parameters folder).</summary>
    public bool IsDataSet => Kind == DataNodeKind.Folder && DataSet is not null;

    public ObservableCollection<DataNode> Children { get; } = [];

    /// <summary>Where the field or parameter is used, one entry per expression.</summary>
    public List<RdlExpressionUse> Uses { get; } = [];

    /// <summary>The items those expressions belong to, each once.</summary>
    public IEnumerable<RdlReportItem> Items => Uses.Where(u => u.Owner is not null).Select(u => u.Owner!)
                                                   .DistinctBy(i => i.Element);

    public bool IsUnused => Kind != DataNodeKind.Folder && Uses.Count == 0;

    /// <summary>"Name (3)" for a used field or parameter, "Name (unused)" otherwise, as the panel shows it.</summary>
    public string Title => Kind == DataNodeKind.Folder ? Name : $"{Name} ({(Uses.Count == 0 ? "unused" : Uses.Count)})";

    /// <summary>Tells the panel that <see cref="Uses"/> was counted again (after an edit of the design).</summary>
    public void UsesChanged()
    {
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(IsUnused));
    }

    [ObservableProperty]
    public partial bool IsExpanded { get; set; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    [ObservableProperty]
    public partial bool IsMatch { get; set; }

    [ObservableProperty]
    public partial bool IsShown { get; set; } = true;

    public override string ToString() => Title;
}

public enum DataNodeKind
{
    Folder,
    Field,
    Parameter,
}
