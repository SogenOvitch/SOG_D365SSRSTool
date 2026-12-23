using D365KnowledgeBase.Reports;
using D365SSRSTool.Core.Design;
using D365SSRSTool.Core.ViewModels;

namespace D365SSRSTool.Tests;

/// <summary>Step C: the bottom pane lists every property of the selection that takes an expression, set or not, and writes it.</summary>
public sealed partial class DesignSelectionTests
{
    private static ExpressionSlot Slot(DesignViewModel design, string key) => design.ExpressionSlots.Single(s => s.Key == key);

    private static string? Apply(DesignViewModel design, string key, string text)
    {
        design.SelectedSlot = Slot(design, key);
        design.ExpressionDraft = text;
        return design.ApplyExpressionDraft();
    }

    [Fact]
    public async Task A_textbox_lists_its_properties_set_or_not_and_a_constant_or_an_expression_is_written()
    {
        DesignViewModel design = await OpenAsync();
        design.SelectedItem = design.Document!.FindItem("D");                    // bold, nothing else set

        Assert.Equal(("d", "Bold", "(10pt)", "(false)"),
                     (Slot(design, "Text/Value").Shown, Slot(design, "Font/FontWeight").Shown, Slot(design, "Font/FontSize").Shown, Slot(design, "Visibility/Hidden").Shown));
        Assert.Contains(design.ExpressionSlots, s => s.Key == "Border/TopBorder Color");
        Assert.Null(Apply(design, "Font/FontSize", "12pt"));
        Assert.Equal("12pt", design.Document.FindItem("D")!.TextRuns[0].Style.Raw("FontSize"));
        Assert.Equal("FontSize of D", design.History.UndoTitle);
        Assert.Equal("Font/FontSize", design.SelectedSlot?.Key);                  // still chosen after the edit

        Assert.Equal("FontSize: \"big\" is not a size (1.5in, 2cm, 10mm, 12pt).", Apply(design, "Font/FontSize", "big"));
        Assert.Null(Apply(design, "Font/FontSize", "=IIf(Fields!Id.Value > 0, \"12pt\", \"8pt\")"));
        Assert.True(Slot(design, "Font/FontSize").IsExpression);
        Assert.Null(Apply(design, "Font/FontWeight", ""));                         // emptied: the default applies
        Assert.Equal("(Normal)", Slot(design, "Font/FontWeight").Shown);
        Assert.Null(Apply(design, "Action/Hyperlink", "=\"https://example.com\""));
        Assert.Equal("=\"https://example.com\"", design.Document.FindItem("D")!.Element
            .SelectSingleNode("*[local-name()='ActionInfo']/*/*/*[local-name()='Hyperlink']")?.InnerText);
    }

    [Fact]
    public async Task Several_items_share_their_slots_mixed_until_one_value_is_written_to_all()
    {
        DesignViewModel design = await OpenAsync();
        design.SelectedItem = design.Document!.FindItem("C");
        design.Select(design.Document.FindItem("D")!, ItemSelection.Toggle);

        Assert.Equal("(mixed)", Slot(design, "Font/FontWeight").Shown);
        design.SelectedSlot = Slot(design, "Font/FontWeight");
        Assert.Equal((string.Empty, false), (design.ExpressionDraft, design.IsDraftChanged));     // mixed: nothing to apply yet
        Assert.Null(Apply(design, "Font/FontWeight", "Bold"));
        Assert.Equal(("Bold", "Bold"), (design.Document.FindItem("C")!.TextRuns[0].Style.Raw("FontWeight"), design.Document.FindItem("D")!.TextRuns[0].Style.Raw("FontWeight")));
        Assert.Equal("FontWeight of 2 items", design.History.UndoTitle);

        design.SelectedItem = design.Document.FindItem("Rule");                  // a line: borders, no text
        Assert.DoesNotContain(design.ExpressionSlots, s => s.Group == "Font");
        Assert.Contains(design.ExpressionSlots, s => s.Key == "Border/Border Color");
    }

    [Fact]
    public async Task Expressions_of_a_tablixs_groups_say_which_and_stay_chosen_after_an_edit()
    {
        static string Hidden(string field) => $"<Visibility><Hidden>=Fields!{field}.Value = \"\"</Hidden></Visibility>";
        string table = TestRdl.LinesTable(
                "<TablixMember><Group Name=\"Details\"><GroupExpressions><GroupExpression>=Fields!Id.Value</GroupExpression><GroupExpression>=Fields!Name.Value</GroupExpression></GroupExpressions></Group>" +
                "<SortExpressions><SortExpression><Value>=Fields!Id.Value</Value></SortExpression></SortExpressions>" +
                $"<TablixMembers><TablixMember>{Hidden("Id")}</TablixMember><TablixMember>{Hidden("Notes")}</TablixMember></TablixMembers></TablixMember>")
            .Replace("<TablixColumnHierarchy><TablixMembers><TablixMember /><TablixMember />",
                     $"<TablixColumnHierarchy><TablixMembers><TablixMember /><TablixMember>{Hidden("Name")}</TablixMember>");
        DesignViewModel design = await OpenAsync(TestRdl.Report2016(TestRdl.DataSet("Lines", "Id", "Name", "Amount", "Notes"), table));
        design.SelectedItem = design.Document!.FindItem("Lines");

        // Those of a row or column are on the row itself (DesignTablixLinesTests).
        Assert.Equal(["GroupExpression (group Details)", "GroupExpression (group Details) 2", "SortExpression (group Details)"],
                     design.ExpressionSlots.Where(s => s.Group == "Expressions").Select(s => s.Name));
        Assert.Null(Apply(design, "Expressions/SortExpression (group Details)", "=Fields!Notes.Value"));
        Assert.Equal(("Expressions/SortExpression (group Details)", "=Fields!Notes.Value"), (design.SelectedSlot?.Key, design.ExpressionDraft));
        Assert.Equal("SortExpression (group Details) of Lines", design.History.UndoTitle);
    }

    [Fact]
    public async Task A_band_lists_its_style_and_an_expression_colours_it()
    {
        DesignViewModel design = await OpenAsync();
        design.SelectedPart = DesignPart.Body;
        Assert.Equal("(Transparent)", Slot(design, "Style/BackgroundColor").Shown);
        Assert.Null(Apply(design, "Style/BackgroundColor", "=IIf(Globals!PageNumber = 1, \"White\", \"LightGray\")"));
        Assert.Equal("=IIf(Globals!PageNumber = 1, \"White\", \"LightGray\")", RdlItemsText(design, "Body"));
    }

    private static string? RdlItemsText(DesignViewModel design, string band) =>
        design.Document!.Xml.SelectSingleNode($"//*[local-name()='{band}']/*[local-name()='Style']/*[local-name()='BackgroundColor']")?.InnerText;
}
