using System.Xml;
using D365KnowledgeBase.Reports;

namespace D365SSRSTool.Core.Design;

/// <summary>What a tablix keeps of its dataset, and in which order, before its groups do the same: its own sorts and filters.</summary>
public sealed record TablixDataProperties(IReadOnlyList<TablixGroupSort> Sorts, IReadOnlyList<TablixGroupFilter> Filters);

public sealed partial class TablixEditor
{
    /// <summary>The sorts and filters of the whole tablix.</summary>
    public TablixDataProperties DataProperties() => new(SortsIn(Child(_item.Element, "SortExpressions")), FiltersIn(Child(_item.Element, "Filters")));

    /// <summary>
    /// Changes the sorts and filters of the whole tablix: only the ones that differ, where Visual Studio writes them
    /// (<c>DataSetName</c>, <c>Filters</c>, <c>SortExpressions</c>). No change at all: an empty list.
    /// </summary>
    public IReadOnlyList<RdlChange> SetDataProperties(TablixDataProperties wanted)
    {
        TablixDataProperties current = DataProperties();
        List<TablixGroupSort> sorts = Sorts(wanted.Sorts);
        List<TablixGroupFilter> filters = Filters(wanted.Filters, current.Filters);
        XmlElement table = _item.Element;
        XmlElement place = Child(table, "DataSetName") ?? Child(table, "TablixRowHierarchy") ?? throw new TablixEditException($"{_item.Name} has no rows.");

        Begin();
        try
        {
            if (!filters.SequenceEqual(current.Filters)) ReplaceAfter(place, Child(table, "Filters"), FiltersElement(filters));
            if (!sorts.SequenceEqual(current.Sorts)) ReplaceAfter(Child(table, "Filters") ?? place, Child(table, "SortExpressions"), SortsElement(sorts));
            return [.. _changes];
        }
        catch
        {
            Rollback();
            throw;
        }
    }

    // An element put in the place of the old one, else after another; the old one removed.
    private void ReplaceAfter(XmlElement after, XmlElement? old, XmlElement? element)
    {
        if (element is not null) _changes.Add(RdlChange.InsertElement(old ?? after, element, after: true));
        if (old is not null) _changes.Add(RdlChange.RemoveElement(old));
    }
}
