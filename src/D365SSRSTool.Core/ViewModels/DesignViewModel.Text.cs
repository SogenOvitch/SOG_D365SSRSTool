using System.Xml;
using D365KnowledgeBase.Reports;
using D365SSRSTool.Core.Design;

namespace D365SSRSTool.Core.ViewModels;

/// <summary>
/// A textbox of several paragraphs, or of pieces with their own font, format or markup (<see cref="TextboxText"/>): the
/// rows and slots of each piece, pieces added, cut out of a text and taken away.
/// </summary>
public sealed partial class DesignViewModel
{
    /// <summary>One textbox is selected, of a schema whose text has pieces: the menu offers to add to it.</summary>
    public bool CanAddText => TextOfSelection() is not null;

    /// <summary>The value edited is one piece of constant text: part of it can be cut out.</summary>
    public bool CanSplitText => PieceEdited() is not null && !RdlExpression.IsExpression(ExpressionDraft) && ExpressionDraft.Length > 1;

    private RdlReportItem? TextOfSelection() =>
        Document is { Version: >= RdlSchemaVersion.Rdl2008 } && _selection is [{ Kind: "Textbox", TextRuns.Count: > 0 } textbox] ? textbox : null;

    // The piece whose value is the slot selected; the only one of its textbox included.
    private RdlTextRun? PieceEdited() =>
        TextOfSelection() is { } textbox && SelectedSlot is { Targets: [{ Path: "Value", Element: null } target] }
            ? textbox.TextRuns.FirstOrDefault(r => r.Element == target.Owner) : null;

    /// <summary>
    /// Adds a piece to the textbox selected: after the one being edited, else after its last one; in that paragraph or
    /// in a new one; read as HTML or not. Its value is then the one edited in the bottom pane. Returns why it was refused, or null.
    /// </summary>
    public string? AddText(string value = "", bool newParagraph = false, bool html = false)
    {
        if (TextOfSelection() is not { } textbox) return Refuse("Select a textbox first.");
        RdlTextRun after = PieceEdited() ?? textbox.TextRuns[^1];
        string what = html ? "HTML placeholder" : newParagraph ? "Paragraph" : "Text";
        // The only text, still empty, becomes the placeholder: alone in its textbox, its paragraphs and lists are read too.
        bool alone = html && textbox.TextRuns is [{ Value: "" }];
        XmlElement added = after.Element;
        List<RdlChange> changes = alone
            ? [.. new[] { ItemProperties.Set(added, "MarkupType", TextboxText.Html), value.Length == 0 ? null : RdlChange.SetProperty(added, "Value", value) }.OfType<RdlChange>()]
            : [TextboxText.Add(after, value, newParagraph, html, out added)];
        if (changes.Count > 0) Do(new DesignEdit($"{what} added to {textbox.Name}", changes));
        ShowPiece(added);
        if (html) Reference.ReportChanged(ofProperty: true);
        Status = $"{what} added to {textbox.Name}" + (value.Length > 0 ? "." : html ? ": type its HTML, or an expression that gives it, in the bottom pane." : ": type it in the bottom pane.")
                 + (html && !alone ? " Beside other texts, SSRS reads the tags of characters only (b, i, u, font, span, a): for paragraphs, headings and lists, leave it alone in its textbox." : string.Empty);
        return null;
    }

    /// <summary>
    /// Makes the selected characters of the text being edited a piece of its own, which then has its own font, format,
    /// label and markup; with none selected, cuts it in two at the caret. Returns why it was refused, or null.
    /// </summary>
    public string? SplitText(int start, int length)
    {
        if (PieceEdited() is not { } piece) return Refuse("Select the value of one text of a textbox first.");
        string text = Normalize(ExpressionDraft);
        if (RdlExpression.IsExpression(text)) return Refuse("An expression is one piece: add a text or a placeholder beside it instead.");
        if (start < 0 || length < 0 || start + length > text.Length || length == text.Length || length == 0 && (start == 0 || start == text.Length))
            return Refuse("Select part of the text first, or put the caret where it is to be cut.");
        string name = SelectionTitle();
        IReadOnlyList<RdlChange> changes = TextboxText.Split(piece.Element, text, start, length, out XmlElement cut);
        Do(new DesignEdit($"Text of {name} cut", changes));
        ShowPiece(cut);
        string shown = RdlItems.PathText(cut, "Value") ?? string.Empty;
        Status = $"\"{shown}\" of {name} is now a text of its own: its font, format, label and markup are set apart.";
        return null;
    }

    private string? RemovePiece(RdlReportItem textbox, RdlTextRun piece)
    {
        string title = TextboxText.Title(textbox, piece);
        if (TextboxText.Remove(textbox, piece) is not { } change) return Refuse($"{textbox.Name} keeps at least one text: empty its value instead.");
        Do(new DesignEdit($"{title} of {textbox.Name} removed", [change]));
        return null;
    }

    private void ShowPiece(XmlElement run)
    {
        if (ExpressionSlots.FirstOrDefault(s => s.Targets is [{ Path: "Value", Element: null } t] && t.Owner == run) is { } slot) SelectedSlot = slot;
    }

    // Each piece of a textbox's text: its value (a cross takes it away when there are others), what makes it a
    // placeholder, its font and its paragraph's alignment; then what adds another one.
    private IEnumerable<PropertyRow> TextRows(RdlReportItem item)
    {
        const string Text = "Text";
        IReadOnlyList<RdlTextRun> runs = item.TextRuns;
        bool pieces = TextOfSelection() is not null;
        foreach (RdlTextRun run in runs)
        {
            XmlElement? paragraph = run.Element.ParentNode?.ParentNode as XmlElement;      // TextRun < TextRuns < Paragraph
            yield return new PropertyRow(Text, TextboxText.Title(item, run), run.Value)
                { Owner = run.Element, Path = "Value", AllowsExpression = true, RemoveWhenEmpty = false, Remove = runs.Count > 1 ? () => RemovePiece(item, run) : null };
            if (pieces)
            {
                yield return new PropertyRow(Text, "  Label", RdlItems.PathText(run.Element, "Label") ?? string.Empty)
                    { Set = text => SetPiece(run, "Label", text) };
                yield return new PropertyRow(Text, "  MarkupType", RdlItems.PathText(run.Element, "MarkupType") ?? "None")
                    { Choices = ["None", TextboxText.Html], AllowsExpression = true, Set = text => SetPiece(run, "MarkupType", text == "None" ? string.Empty : text) };
            }
            yield return new PropertyRow(Text, "  Font", Font(run.Style));
            foreach (string name in RunStyles) yield return StyleRow(Text, "  " + name, name, run.Element, run.Style);
            if (runs.FirstOrDefault(r => r.Paragraph == run.Paragraph)?.Element == run.Element)
                yield return StyleRow(Text, "  TextAlign", "TextAlign", paragraph, run.ParagraphStyle);
        }
        if (!pieces) yield break;
        List<string> fields = DataRegionOf(item) is { } region ? FieldExpressions(region) : [];
        yield return new PropertyRow(Text, "Add text", string.Empty) { Suggestions = fields, Set = text => text.Length == 0 ? null : AddLast(text, newParagraph: false) };
        yield return new PropertyRow(Text, "Add paragraph", string.Empty) { Suggestions = fields, Set = text => text.Length == 0 ? null : AddLast(text, newParagraph: true) };

        string? AddLast(string text, bool newParagraph)
        {
            ShowPiece(item.TextRuns[^1].Element);
            return AddText(text, newParagraph);
        }
    }

    private string? SetPiece(RdlTextRun run, string name, string text)
    {
        if (ItemProperties.Set(run.Element, name, text.Length == 0 ? null : text) is not { } change) return null;
        Do(new DesignEdit($"{name} of {SelectionTitle()}", [change]));
        if (name == "MarkupType") Reference.ReportChanged(ofProperty: true);
        return null;
    }

    // Several pieces: each has its value and its markup to edit; the rest of the slots are set on all of them.
    private static IEnumerable<ExpressionSlot> SlotsByPiece(RdlReportItem item, IEnumerable<ExpressionSlot> slots)
    {
        IReadOnlyList<RdlTextRun> runs = item.TextRuns;
        foreach (ExpressionSlot slot in slots)
        {
            if (runs.Count < 2 || slot is not { Group: "Text", Name: "Value" or "MarkupType" }) yield return slot;
            else
                foreach (RdlTextRun run in runs)
                    yield return slot with { Name = $"{slot.Name} ({TextboxText.Title(item, run).ToLowerInvariant()})", Targets = [.. slot.Targets.Where(t => t.Owner == run.Element)] };
        }
    }
}
