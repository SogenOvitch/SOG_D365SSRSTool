using CommunityToolkit.Mvvm.ComponentModel;
using D365KnowledgeBase.Reports;

namespace D365SSRSTool.Core.Design;

/// <summary>One step of the history: what the user did, as one or more changes of the RDL undone together.</summary>
public sealed class DesignEdit(string title, IReadOnlyList<RdlChange> changes)
{
    /// <summary>What it did, for Undo's tooltip: <c>Top of Title</c>.</summary>
    public string Title { get; } = title;

    public IReadOnlyList<RdlChange> Changes { get; } = changes;

    internal void Undo()
    {
        for (int i = Changes.Count - 1; i >= 0; i--) Changes[i].Undo();
    }

    internal void Redo()
    {
        foreach (RdlChange change in Changes) change.Redo();
    }
}

/// <summary>
/// The edits of the design shown, for Undo and Redo, and whether it differs from what was last saved (or opened): a
/// design edited then brought back by Undo to its saved state is not dirty.
/// </summary>
public sealed partial class EditHistory : ObservableObject
{
    private readonly List<DesignEdit> _done = [];
    private readonly List<DesignEdit> _undone = [];
    private int _savedAt;                     // how many edits were done when the design was saved; -1: that state is gone

    public bool CanUndo => _done.Count > 0;

    public bool CanRedo => _undone.Count > 0;

    /// <summary>The design differs from the file: edits done since it was saved, or saved edits undone.</summary>
    public bool IsDirty => _done.Count != _savedAt;

    public string? UndoTitle => _done.Count > 0 ? _done[^1].Title : null;

    public string? RedoTitle => _undone.Count > 0 ? _undone[^1].Title : null;

    /// <summary>Records an edit already applied; what was undone can no longer be redone.</summary>
    public void Record(DesignEdit edit)
    {
        if (_savedAt > _done.Count) _savedAt = -1;          // the saved state was among the edits undone
        _done.Add(edit);
        _undone.Clear();
        Changed();
    }

    public DesignEdit? Undo()
    {
        if (_done.Count == 0) return null;
        DesignEdit edit = _done[^1];
        _done.RemoveAt(_done.Count - 1);
        edit.Undo();
        _undone.Add(edit);
        Changed();
        return edit;
    }

    public DesignEdit? Redo()
    {
        if (_undone.Count == 0) return null;
        DesignEdit edit = _undone[^1];
        _undone.RemoveAt(_undone.Count - 1);
        edit.Redo();
        _done.Add(edit);
        Changed();
        return edit;
    }

    /// <summary>The design as it is now is the file's.</summary>
    public void MarkSaved()
    {
        _savedAt = _done.Count;
        Changed();
    }

    /// <summary>Forgets every edit: another design is shown.</summary>
    public void Clear()
    {
        _done.Clear();
        _undone.Clear();
        _savedAt = 0;
        Changed();
    }

    private void Changed()
    {
        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(CanRedo));
        OnPropertyChanged(nameof(IsDirty));
        OnPropertyChanged(nameof(UndoTitle));
        OnPropertyChanged(nameof(RedoTitle));
    }
}
