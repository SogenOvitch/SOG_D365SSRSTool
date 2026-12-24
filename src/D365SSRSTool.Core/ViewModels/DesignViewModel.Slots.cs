using System.Collections.ObjectModel;
using System.Xml;
using CommunityToolkit.Mvvm.ComponentModel;
using D365KnowledgeBase.Reports;
using D365SSRSTool.Core.Design;

namespace D365SSRSTool.Core.ViewModels;

/// <summary>
/// Step C: the bottom pane edits every property of the selection that takes an expression, set or not
/// (<see cref="SlotCatalog"/>): a value starting with = is an expression, anything else a constant; emptied, the property
/// goes (its default applies). Several items or text runs: one value written to all of them, "(mixed)" until then.
/// <see cref="SelectedExpression"/> follows the slot (its references, the editor's aids), and the slot follows it.
/// </summary>
public sealed partial class DesignViewModel
{
    /// <summary>The properties of the selection that take an expression, by group; one item also lists its other expressions.</summary>
    public ObservableCollection<ExpressionSlot> ExpressionSlots { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDraftChanged), nameof(CanSplitText))]
    public partial ExpressionSlot? SelectedSlot { get; set; }

    private string? _preferredSlot;                 // the key of the slot the user last chose: kept from item to item
    private bool _fillingSlots, _slotDriving;

    // The slots of one item, a tablix's own sorts and filters, then its other expressions (a chart's series, a textbox's interactive sort, a tablix's
    // group, sort and filter expressions, also those of its groups' nodes; not those of its rows and columns, which are
    // selected themselves), each edited on its own element.
    private List<ExpressionSlot> ItemSlots(RdlReportItem item)
    {
        List<ExpressionSlot> own = [.. SlotsByPiece(item, SlotCatalog.Of(item))];
        if (item.Kind == "Tablix") own.AddRange([.. SortSlots(RdlItems.Child(item.Element, "SortExpressions")), .. FilterSlots(RdlItems.Child(item.Element, "Filters"))]);
        return [.. own, .. SlotCatalog.Others(item, _uses, own)];
    }

    // The slots of what the panels show: the items, the part or the group selected.
    private void FillSlots(IReadOnlyList<ExpressionSlot> slots)
    {
        _fillingSlots = true;
        try
        {
            ExpressionSlots.Clear();
            SelectedSlot = null;
            if (Document is not { Version: not RdlSchemaVersion.Rdl2005 }) return;
            foreach (ExpressionSlot slot in slots) ExpressionSlots.Add(slot);
            SelectedSlot = ExpressionSlots.FirstOrDefault(s => s.Key == _preferredSlot)
                           ?? (SelectedExpression is { } chosen ? SlotOf(chosen) : null)
                           ?? ExpressionSlots.FirstOrDefault(s => s.IsExpression) ?? ExpressionSlots.FirstOrDefault();
        }
        finally
        {
            _fillingSlots = false;
        }
    }

    private ExpressionSlot? SlotOf(RdlExpressionUse use) => ExpressionSlots.FirstOrDefault(s => s.Targets is [var t] && t.Current == use.Element);

    partial void OnSelectedSlotChanged(ExpressionSlot? value)
    {
        if (!_fillingSlots && value is not null) _preferredSlot = value.Key;
        RdlExpressionUse? use = value?.Targets is [var target] && target.Current is { } current ? _uses.FirstOrDefault(u => u.Element == current) : null;
        _slotDriving = true;
        try
        {
            if (SelectedExpression != use) SelectedExpression = use;
        }
        finally
        {
            _slotDriving = false;
        }
        if (value is null) return;
        ExpressionDraft = value.Text ?? string.Empty;
        if (use is null) FillInsertables(ScopeDataSet(SelectionItem) ?? _onlyDataSet);
        OnPropertyChanged(nameof(IsDraftChanged));
        if (value.Key != _referenceSlot) Reference.ReportChanged(ofProperty: true);
        _referenceSlot = value.Key;
    }

    private string? _referenceSlot;                 // the property whose values the reference last opened on

    // A use chosen elsewhere (a test, a search): its slot is chosen with it.
    private void FollowExpression(RdlExpressionUse use)
    {
        if (!_slotDriving && !_fillingSlots && SlotOf(use) is { } slot && slot != SelectedSlot) SelectedSlot = slot;
    }

    // The draft written to every target of the slot, one undo step: a constant size checked first; emptied, the
    // property goes (a text run's Value is kept, empty).
    private string? ApplySlot(ExpressionSlot slot, string text)
    {
        if (Document is null) return Refuse("Open a report first.");
        if (slot.Set is { } set) return text == (slot.Text ?? string.Empty) ? null : set(text);
        if (slot.IsSize && text.Length > 0 && !RdlExpression.IsExpression(text))
        {
            if (!RdlSize.TryParse(text, out RdlSize size)) return Refuse($"{slot.Name}: \"{text}\" is not a size (1.5in, 2cm, 10mm, 12pt).");
            if (size.Value < 0) return Refuse($"{slot.Name}: a size cannot be negative.");
        }
        bool remove = text.Length == 0 && !slot.KeepWhenEmpty;
        List<RdlChange> changes = [.. slot.Targets.Select(t => t.Element is { } e ? RdlChange.SetText(e, text) : remove ? Removed(t) : RdlChange.SetProperty(t.Owner, t.Path, text))
                                                  .OfType<RdlChange>()];
        if (changes.Count == 0) return null;
        Do(new DesignEdit($"{slot.Name} of {SelectionTitle()}", changes));
        return null;
    }

    // A property taken away, with the elements that held nothing else (ActionInfo/Actions/Action for a hyperlink); a
    // Style stays, empty, as Visual Studio writes it.
    private static RdlChange? Removed(SlotTarget target)
    {
        if (target.Current is not { } removed) return null;
        while (removed.ParentNode is XmlElement parent && parent != target.Owner && parent.LocalName != "Style"
               && !parent.HasAttribute("Name") && parent.ChildNodes.OfType<XmlElement>().Count() == 1)
            removed = parent;
        return RdlChange.RemoveElement(removed);
    }
}
