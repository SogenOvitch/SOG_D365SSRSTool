using System.Xml;
using D365KnowledgeBase.Reports;
using D365SSRSTool.Core.Design;

namespace D365SSRSTool.Tests;

/// <summary>Undo, redo and the saved point of a design's edits.</summary>
public sealed class EditHistoryTests
{
    private readonly XmlElement _top;

    public EditHistoryTests()
    {
        var document = new XmlDocument { PreserveWhitespace = true };
        document.LoadXml("<Textbox><Top>1in</Top></Textbox>");
        _top = (XmlElement)document.DocumentElement!.FirstChild!;
    }

    private DesignEdit Edit(string text) => new($"Top {text}", [RdlChange.SetText(_top, text)!]);

    [Fact]
    public void Undo_and_redo_walk_the_edits_back_and_forth()
    {
        var history = new EditHistory();
        history.Record(Edit("2in"));
        history.Record(Edit("3in"));

        Assert.Equal("Top 3in", history.Undo()!.Title);
        Assert.Equal("2in", _top.InnerText);
        Assert.Equal("Top 3in", history.RedoTitle);
        Assert.Equal("Top 2in", history.Undo()!.Title);
        Assert.Equal("1in", _top.InnerText);
        Assert.False(history.CanUndo);
        Assert.Null(history.Undo());

        history.Redo();
        Assert.Equal("2in", _top.InnerText);
    }

    [Fact]
    public void A_new_edit_after_an_undo_drops_what_was_undone()
    {
        var history = new EditHistory();
        history.Record(Edit("2in"));
        history.Undo();
        history.Record(Edit("5in"));

        Assert.False(history.CanRedo);
        Assert.Equal("Top 5in", history.UndoTitle);
    }

    [Fact]
    public void Dirty_follows_the_distance_to_the_saved_point()
    {
        var history = new EditHistory();
        Assert.False(history.IsDirty);
        history.Record(Edit("2in"));
        Assert.True(history.IsDirty);
        history.MarkSaved();
        Assert.False(history.IsDirty);

        history.Undo();
        Assert.True(history.IsDirty);                   // back before the save: the file has 2in
        history.Redo();
        Assert.False(history.IsDirty);
    }

    [Fact]
    public void A_saved_point_that_cannot_be_reached_again_stays_dirty()
    {
        var history = new EditHistory();
        history.Record(Edit("2in"));
        history.MarkSaved();
        history.Undo();
        history.Record(Edit("4in"));                    // the saved state (2in) is gone from the history

        Assert.True(history.IsDirty);
        history.Undo();
        Assert.True(history.IsDirty);                   // 1in, not the saved 2in
    }
}
