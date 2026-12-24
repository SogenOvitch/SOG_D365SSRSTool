using D365KnowledgeBase.Reports;
using D365SSRSTool.Core.Catalog;
using D365SSRSTool.Core.Design;
using D365SSRSTool.Core.ViewModels;

namespace D365SSRSTool.Tests;

/// <summary>A textbox of several paragraphs and pieces: added, cut out of a text, formatted apart, read as HTML, taken away.</summary>
public sealed class DesignTextTests : IDisposable
{
    private readonly FakePackagesFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    private async Task<DesignViewModel> OpenAsync(string value = "Invoice due today")
    {
        string rdl = TestRdl.Report2016(TestRdl.DataSet("Data", "Id", "Name", "Amount", "Notes"),
            TestRdl.Textbox("Title", value, "1in", "0in", "2in", "0.3in", runStyle: "<FontSize>12pt</FontSize>").Replace("<Style /></Paragraph>", "<Style><TextAlign>Center</TextAlign></Style></Paragraph>")
            + TestRdl.LinesTable().Replace("<DataSetName>Lines<", "<DataSetName>Data<"));
        string path = _folder.WriteReport("Pkg", "Model", "Invoice", TestRdl.AxReport("Invoice", ("Report", rdl)));
        var design = new DesignViewModel { PackagesFolder = _folder.Root };
        await design.OpenAsync(new ReportEntry("Invoice", "Model", "Pkg", path));
        design.SelectedItem = design.Document!.FindItem("Title");
        return design;
    }

    private static PropertyRow Row(DesignViewModel design, string name, int nth = 0) => design.Properties.Where(p => p.Name.Trim() == name).ElementAt(nth);

    private static string? Edit(DesignViewModel design, string name, string text, int nth = 0) => design.EditProperty(Row(design, name, nth), text);

    // "1:Invoice |1:due|2:..."
    private static string Pieces(DesignViewModel design) => string.Join("|", design.SelectedItem!.TextRuns.Select(r => $"{r.Paragraph + 1}:{r.Value}"));

    private static string Rdl(DesignViewModel design) => design.SelectedItem!.Element.OuterXml.Replace($" xmlns=\"{RdlNamespaces.Rdl2016}\"", "");

    [Fact]
    public async Task Part_of_a_text_is_cut_out_and_formatted_apart()
    {
        DesignViewModel design = await OpenAsync();
        string read = design.Document!.ToText();
        design.SelectedSlot = design.ExpressionSlots.First(s => s.Name == "Value");
        Assert.True(design.CanSplitText);

        Assert.Null(design.SplitText(8, 3));

        Assert.Equal("1:Invoice |1:due|1: today", Pieces(design));
        Assert.All(design.SelectedItem!.TextRuns, r => Assert.Equal("12pt", r.Style.FontSize));
        Assert.Equal("Value (paragraph 1, text 2)", design.SelectedSlot!.Name);
        Assert.Equal("due", design.ExpressionDraft);
        Assert.Equal(["Paragraph 1, text 1", "Paragraph 1, text 2", "Paragraph 1, text 3"], design.Properties.Where(p => p.Name.StartsWith("Paragraph")).Select(p => p.Name));

        Assert.Null(Edit(design, "FontWeight", "Bold", nth: 1));
        Assert.Equal(["Normal", "Bold", "Normal"], design.SelectedItem.TextRuns.Select(r => r.Style.FontWeight));

        design.ExpressionDraft = "overdue";                                             // the bottom pane edits that piece alone
        Assert.Null(design.ApplyExpressionDraft());
        Assert.Equal("1:Invoice |1:overdue|1: today", Pieces(design));

        while (design.History.CanUndo) design.Undo();
        Assert.Equal(read, design.Document.ToText());
    }

    [Fact]
    public async Task A_text_is_cut_in_two_at_the_caret_and_an_expression_is_not()
    {
        DesignViewModel design = await OpenAsync();
        design.SelectedSlot = design.ExpressionSlots.First(s => s.Name == "Value");
        Assert.Contains("Select part of the text", design.SplitText(0, 0));
        Assert.Contains("Select part of the text", design.SplitText(0, 17));
        Assert.Null(design.SplitText(12, 0));
        Assert.Equal("1:Invoice due |1:today", Pieces(design));
        Assert.Equal("today", design.ExpressionDraft);
        Assert.Null(design.SplitText(0, 2));
        Assert.Equal("1:Invoice due |1:to|1:day", Pieces(design));
        Assert.Equal("to", design.ExpressionDraft);

        design = await OpenAsync("=Fields!Id.Value");
        design.SelectedSlot = design.ExpressionSlots.First(s => s.Name == "Value");
        Assert.False(design.CanSplitText);
        Assert.Contains("one piece", design.SplitText(2, 3));
    }

    [Fact]
    public async Task An_HTML_placeholder_is_added_after_the_text()
    {
        DesignViewModel design = await OpenAsync();

        Assert.Null(design.AddText(html: true));
        design.ExpressionDraft = "<b>Due</b> today";
        Assert.Null(design.ApplyExpressionDraft());

        Assert.Equal("1:Invoice due today|1:<b>Due</b> today", Pieces(design));
        Assert.Contains("<TextRun><Value>&lt;b&gt;Due&lt;/b&gt; today</Value><MarkupType>HTML</MarkupType><Style><FontSize>12pt</FontSize></Style></TextRun>", Rdl(design));
        Assert.Equal(("None", "HTML"), (Row(design, "MarkupType").Value, Row(design, "MarkupType", 1).Value));

        Assert.Null(Edit(design, "Label", "Terms", nth: 1));
        Assert.Contains("<TextRun><Label>Terms</Label><Value>", Rdl(design));
        Assert.Null(Edit(design, "MarkupType", "none", nth: 1));
        Assert.DoesNotContain("MarkupType", Rdl(design));
        Assert.Contains("None or HTML", Edit(design, "MarkupType", "RTF", nth: 1));
    }

    [Fact]
    public async Task An_empty_textbox_becomes_the_HTML_placeholder_and_the_tags_are_listed()
    {
        DesignViewModel design = await OpenAsync(string.Empty);
        await design.Reference.LoadAsync();

        Assert.Null(design.AddText(html: true));

        Assert.Equal("1:", Pieces(design));
        Assert.Contains("<MarkupType>HTML</MarkupType>", Rdl(design));
        Assert.DoesNotContain("Beside other texts", design.Status);
        Assert.Equal("HTML tags", design.Reference.SelectedCategory!.Name);
        ExpressionItem bold = design.Reference.Items.Single(i => i.Name == "<b>"), link = design.Reference.Items.Single(i => i.Name == "<a>");
        Assert.Equal(("Pay <b>now</b>", 10), bold.InsertInto("Pay now", 4, 3));
        Assert.Equal(("=\"<b></b>\" & Fields!Id.Value", 5), bold.InsertInto("=\"\" & Fields!Id.Value", 2, 0));
        Assert.Equal("=\"<a href=\"\"https://\"\"></a>\"", link.InsertInto("=\"\"", 2, 0).Text);

        Assert.Null(design.AddText(html: true));                                       // not empty of markup, but of text: still the only one
        Assert.Equal("1:", Pieces(design));
    }

    [Fact]
    public async Task Paragraphs_are_added_with_the_alignment_of_the_one_before_and_taken_away()
    {
        DesignViewModel design = await OpenAsync();
        string read = design.Document!.ToText();

        Assert.Null(design.AddText("Second", newParagraph: true));
        Assert.Equal("1:Invoice due today|2:Second", Pieces(design));
        Assert.Equal("Center", design.SelectedItem!.TextRuns[1].ParagraphStyle.TextAlign);
        Assert.Null(Edit(design, "Add text", " text"));
        Assert.Null(Edit(design, "Add paragraph", "Third"));
        Assert.Equal("1:Invoice due today|2:Second|2: text|3:Third", Pieces(design));

        Assert.Null(Row(design, "Paragraph 3").Remove!());
        Assert.Null(Row(design, "Paragraph 2, text 1").Remove!());
        Assert.Null(Row(design, "Paragraph 1").Remove!());
        Assert.Equal("1: text", Pieces(design));
        Assert.False(Row(design, "Paragraph 1").CanRemove);                              // a textbox keeps one

        while (design.History.CanUndo) design.Undo();
        Assert.Equal(read, design.Document.ToText());
    }

    [Fact]
    public async Task In_a_table_the_rows_that_add_text_propose_its_fields()
    {
        DesignViewModel design = await OpenAsync();
        Assert.Empty(Row(design, "Add text").Suggestions!);
        design.SelectedItem = design.Document!.FindItem("D1");
        Assert.Contains("=Fields!Name.Value", Row(design, "Add text").Suggestions!);
        Assert.Null(Edit(design, "Add text", "=Fields!Name.Value"));
        Assert.Equal("1:=Fields!Id.Value|1:=Fields!Name.Value", Pieces(design));
        Assert.Equal("\u00ABExpr\u00BB", design.DisplayText(design.SelectedItem!.TextRuns[1]));
        Assert.Null(Edit(design, "Label", "Customer name", nth: 1));
        Assert.Equal("\u00ABCustomer name\u00BB", design.DisplayText(design.SelectedItem.TextRuns[1]));
    }
}
